using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ForgeControl.Services;

/// <summary>
/// A printer's camera for every viewer (printer cards and pop-outs share one). Smooth H.264 over WebRTC when the
/// printer offers it; the MJPEG stream shows a picture straight away while WebRTC connects, and takes over again
/// if WebRTC drops (WebRTC is retried in the background). Use from the UI thread.
/// </summary>
public sealed class CameraFeed
{
    static readonly Dictionary<string, CameraFeed> Shared = new();

    /// <summary>The printer's own camera, and a USB camera plugged into it (the firmware serves it as a second one).</summary>
    public const string BuiltIn = "webcam", Usb = "webcam2";

    /// <summary>The shared feed for one of a printer's cameras (<see cref="BuiltIn"/> or <see cref="Usb"/>).</summary>
    public static CameraFeed For(string host, int webPort, string name, string path = BuiltIn, string kind = PrinterKind.U1)
    {
        var key = $"{host}:{webPort}/{path}/{PrinterKind.Normalize(kind)}";   // the address differs per kind
        if (!Shared.TryGetValue(key, out var f)) Shared[key] = f = new CameraFeed(host, webPort, path == BuiltIn ? name : name + " USB", path, kind);
        return f;
    }

    /// <summary>The MJPEG stream URL: the U1's /webcam/stream.mjpg, or Rinkhals' mjpg-streamer /webcam/?action=stream.</summary>
    public static Uri StreamUrl(string host, int webPort, string path = BuiltIn, string kind = PrinterKind.U1)
    {
        if (PrinterKind.IsKobra(kind))
            return new Uri($"http://{host}{(webPort == 80 ? "" : ":" + webPort)}/webcam/?action=stream");
        return new Uri($"http://{host}:{webPort}/{path}/stream.mjpg");
    }

    /// <summary>A still picture URL for a notification: the U1's snapshot.jpg, or Rinkhals' mjpg-streamer snapshot.</summary>
    public static Uri SnapshotUrl(string host, int webPort, string kind = PrinterKind.U1, string? camera = null)
    {
        if (PrinterKind.IsKobra(kind))
            return new Uri($"http://{host}{(webPort == 80 ? "" : ":" + webPort)}/webcam/?action=snapshot");
        return new Uri(camera == null ? $"http://{host}:{webPort}/webcam/snapshot.jpg" : $"http://{host}:{webPort}/{camera}/snapshot.jpg");
    }

    /// <summary>Which camera this is: <see cref="BuiltIn"/> or <see cref="Usb"/>.</summary>
    public string Path => _path;

    /// <summary>The WebRTC setting changed: switch every running camera over.</summary>
    public static void SettingChanged()
    {
        foreach (var f in Shared.Values) f.ApplySetting();
    }

    readonly string _host, _name, _path;
    readonly string _kind;
    readonly bool _webRtc;
    readonly int _webPort;
    readonly MjpegStream _mjpeg;
    readonly Dictionary<object, int> _viewers = new();
    int _width = 1280;

    WebRtcSession? _rtc;
    WebRtcSession? _next;                 // a second session, opened before the printer closes the old one
    bool _swapOff;                        // the printer kept the first session only: no more swaps this run
    int _promoting;
    DispatcherTimer? _swapTimer, _nextWait, _holdTimer;
    long _sessionStart, _liveSince;       // for the log: how long each session lasted
    long _dropAt;                         // when the last drop happened, for "back after X s"
    int _swapFails;                       // how many second sessions came up empty
    bool _hold;                           // keep the last picture while WebRTC reconnects
    bool _rtcLive, _everLive;
    int _failures;
    long _watched;                        // time someone watched, added up in ms: for "no gaps in 2 h 14 min"
    long _watchingSince;                  // when the current spell of watching began (0: nobody is watching)
    int _gaps;                                 // drops that came back, since this feed started
    double _longestGap;
    DispatcherTimer? _retry;
    WriteableBitmap? _bitmap;
    DecodedFrame? _pending;
    int _postPending;
    int _rtcFrames;
    long _rtcWindow;
    double _rtcFps;

    public event Action<BitmapSource>? FrameReady;
    public event Action<bool>? LiveChanged;

    /// <summary>The latest picture, so a viewer joining a running feed shows one straight away.</summary>
    public BitmapSource? LastFrame { get; private set; }
    public bool IsLive { get; private set; }
    /// <summary>Frames per second arriving from the printer.</summary>
    public double Fps => _rtcLive ? _rtcFps : _mjpeg.Fps;
    /// <summary>"WebRTC" while the smooth H.264 stream is showing, else "MJPEG".</summary>
    public string Mode => _rtcLive ? "WebRTC" : "MJPEG";

    CameraFeed(string host, int webPort, string name, string path, string kind)
    {
        _host = host; _webPort = webPort; _name = name; _path = path;
        _kind = PrinterKind.Normalize(kind);
        _webRtc = PrinterKind.IsU1(_kind);
        _mjpeg = MjpegStream.For(StreamUrl(host, webPort, path, _kind));
        _mjpeg.FrameReady += f => { if (!_rtcLive && _viewers.Count > 0) Emit(f); };
        _mjpeg.LiveChanged += _ => UpdateLive();
    }

    /// <summary>A viewer starts watching, wanting pictures this wide (1280 for a card, 1920 for a pop-out).</summary>
    public void AddViewer(object viewer, int decodeWidth)
    {
        _viewers[viewer] = decodeWidth;
        // Only time someone watches counts towards the gap report: an unwatched camera's drops are not gaps you saw.
        if (_viewers.Count == 1) _watchingSince = Environment.TickCount64;
        _width = _viewers.Values.Max();
        if (_rtc != null) _rtc.Half = UseHalf;
        if (_next != null) _next.Half = UseHalf;
        if (!_rtcLive) _mjpeg.AddViewer(this, _width);
        StartRtc();
        UpdateLive();
    }

    /// <summary>A viewer stops watching; everything closes when nobody is.</summary>
    public void RemoveViewer(object viewer)
    {
        if (!_viewers.Remove(viewer)) return;
        if (_viewers.Count > 0)
        {
            _width = _viewers.Values.Max();
            if (_rtc != null) _rtc.Half = UseHalf;
            if (_next != null) _next.Half = UseHalf;
            if (!_rtcLive) _mjpeg.AddViewer(this, _width);
            return;
        }
        if (_watchingSince != 0)
        {
            _watched += Environment.TickCount64 - _watchingSince;
            _watchingSince = 0;
        }
        _dropAt = 0;   // a drop while nobody watched is not a gap they saw
        StopRtc();
        _retry?.Stop(); _retry = null;
        _holdTimer?.Stop(); _holdTimer = null;
        _hold = false;
        _mjpeg.RemoveViewer(this);
        LastFrame = null;
        UpdateLive();
    }

    /// <summary>Printer cards get 960×540 pictures (a quarter of the work); a pop-out gets the full 1920×1080.</summary>
    bool UseHalf => _width < 1920;

    // The printer closes a WebRTC session 60 minutes after it starts (measured: 59:57 to 60:02, on every printer).
    // A second session is opened just before that, and swapped in when it shows a picture, so the video doesn't stop.
    static readonly TimeSpan SwapAfter = TimeSpan.FromMinutes(58);
    static readonly TimeSpan SwapWaitForPicture = TimeSpan.FromSeconds(20);   // WebRtcSession allows 25 s to a first picture
    /// <summary>How long the last picture stays up while WebRTC reconnects, before MJPEG takes over.</summary>
    static readonly TimeSpan HoldBeforeMjpeg = TimeSpan.FromSeconds(5);
    /// <summary>A session that showed pictures this long counts as a healthy one that ended (the 60-minute limit).</summary>
    static readonly TimeSpan HealthySession = TimeSpan.FromSeconds(60);

    void ApplySetting()
    {
        if (_webRtc && App.Settings.CameraWebRtc) { _failures = 0; _swapOff = false; _swapFails = 0; _retry?.Stop(); _retry = null; StartRtc(); }
        else if (_rtc != null)
        {
            StopRtc();
            if (_viewers.Count > 0) _mjpeg.AddViewer(this, _width);
            UpdateLive();
        }
    }

    void StartRtc()
    {
        if (!_webRtc || _rtc != null || _retry != null || _viewers.Count == 0 || !App.Settings.CameraWebRtc) return;
        var s = new WebRtcSession(_host, _webPort, _path) { Half = UseHalf };
        _rtc = s;
        _sessionStart = Environment.TickCount64;
        _statsAt = 0;
        s.Frame += f => OnRtcFrame(s, f);
        s.Failed += why => Application.Current?.Dispatcher.BeginInvoke(() => OnFailed(s, why));
        s.Start();
        StartSwapClock();
    }

    void StopRtc()
    {
        var s = _rtc;
        _rtc = null;
        _rtcLive = false;
        _swapTimer?.Stop(); _swapTimer = null;
        _nextWait?.Stop(); _nextWait = null;
        _next?.Dispose(); _next = null;
        s?.Dispose();
    }

    // ---- swapping to a new session before the printer's 60-minute limit ----

    void StartSwapClock()
    {
        _swapTimer?.Stop();
        _swapTimer = new DispatcherTimer { Interval = SwapAfter };
        _swapTimer.Tick += (_, _) => { _swapTimer?.Stop(); _swapTimer = null; StartNext(); };
        _swapTimer.Start();
    }

    /// <summary>A second session in the background, before the printer's 60-minute limit closes the first.
    /// It takes over the moment it shows a picture, so the video never stops.</summary>
    void StartNext()
    {
        if (_rtc == null || _next != null || _swapOff || _viewers.Count == 0 || !App.Settings.CameraWebRtc) return;
        var s = new WebRtcSession(_host, _webPort, _path) { Half = UseHalf };
        _next = s;
        s.Frame += f => OnRtcFrame(s, f);
        s.Failed += why => Application.Current?.Dispatcher.BeginInvoke(() => OnFailed(s, why));
        s.Start();
        Log.Info($"{_name} camera: opening a second WebRTC session before the 60-minute limit");
        // No picture: the printer keeps one session per camera. Close it and let a real drop reconnect instead.
        _nextWait = new DispatcherTimer { Interval = SwapWaitForPicture };
        _nextWait.Tick += (_, _) =>
        {
            _nextWait?.Stop(); _nextWait = null;
            if (_next != null) GiveUpSwapping(_next, "no second picture");
        };
        _nextWait.Start();
    }

    /// <summary>Which session failed decides what happens: the background one is dropped, the live one reconnects
    /// (a session that was promoted starts out as <see cref="_next"/> and is the live one by the time it fails).</summary>
    void OnFailed(WebRtcSession s, string why)
    {
        if (s == _next) OnNextFailed(s, why);
        else OnRtcFailed(s, why);
    }

    void OnNextFailed(WebRtcSession s, string why)
    {
        if (s != _next) return;
        GiveUpSwapping(s, why);
    }

    void GiveUpSwapping(WebRtcSession? s, string why)
    {
        _nextWait?.Stop(); _nextWait = null;
        if (s != null) { if (s == _next) _next = null; s.Dispose(); }
        if (_swapOff) return;
        // One empty try can be a slow printer; only stop trying after a few, and try again next hour until then.
        _swapFails++;
        if (_swapFails < 3)
        {
            Log.Info($"{_name} camera: no second WebRTC session yet ({why}); will try again next hour");
            return;
        }
        _swapOff = true;
        Log.Info($"{_name} camera: no second WebRTC session after {_swapFails} tries ({why}); each drop reconnects instead");
    }

    /// <summary>The background session has a picture: it becomes the live one, and the old one closes.</summary>
    void Promote(WebRtcSession s, DecodedFrame f)
    {
        if (s != _next) { s.Return(f); return; }
        _nextWait?.Stop(); _nextWait = null;
        var old = _rtc;
        _rtc = s;
        _next = null;
        s.Half = UseHalf;
        _rtcLive = true;
        _hold = false;
        _holdTimer?.Stop(); _holdTimer = null;
        _sessionStart = _liveSince = Environment.TickCount64;
        _statsAt = 0;
        _swapFails = 0;
        Log.Info($"{_name} camera: WebRTC swapped to a new session before the 60-minute limit; no gap");
        old?.Dispose();
        StartSwapClock();
        Draw(f);
        s.Return(f);
    }

    // Decoder thread: keep only the newest picture; draw it when the UI is free.
    void OnRtcFrame(WebRtcSession s, DecodedFrame f)
    {
        if (s == _next)
        {
            // The background session's first picture: take over with it (the UI thread owns _rtc and _next).
            if (Interlocked.Exchange(ref _promoting, 1) != 0) { s.Return(f); return; }
            Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                Interlocked.Exchange(ref _promoting, 0);
                Promote(s, f);
            });
            return;
        }
        if (s != _rtc) { s.Return(f); return; }   // a session we let go of
        var old = Interlocked.Exchange(ref _pending, f);
        if (old != null) s.Return(old);
        if (Interlocked.Exchange(ref _postPending, 1) != 0) return;
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            Interlocked.Exchange(ref _postPending, 0);
            var frame = Interlocked.Exchange(ref _pending, null);
            if (frame == null) return;
            if (s != _rtc || _viewers.Count == 0) { s.Return(frame); return; }
            Draw(frame);
            s.Return(frame);
        });
    }

    void Draw(DecodedFrame f)
    {
        if (_bitmap == null || _bitmap.PixelWidth != f.Width || _bitmap.PixelHeight != f.Height)
            _bitmap = new WriteableBitmap(f.Width, f.Height, 96, 96, PixelFormats.Bgr32, null);
        _bitmap.WritePixels(new Int32Rect(0, 0, f.Width, f.Height), f.Pixels, f.Width * 4, 0);

        if (!_rtcLive)
        {
            // WebRTC has a picture: it takes over and the MJPEG connection closes.
            _rtcLive = true;
            _liveSince = Environment.TickCount64;
            _hold = false;
            _holdTimer?.Stop(); _holdTimer = null;
            var gap = _dropAt == 0 ? -1 : (Environment.TickCount64 - _dropAt) / 1000.0;
            _dropAt = 0;
            if (!_everLive || gap < 0) Log.Info($"{_name} camera: WebRTC H.264 video");
            else
            {
                _gaps++;
                _longestGap = Math.Max(_longestGap, gap);
                Log.Info($"{_name} camera: WebRTC H.264 video, back after {gap:0.0} s");
            }
            _everLive = true;
            _failures = 0;
            _mjpeg.RemoveViewer(this);
            _rtcFrames = 0;
            _rtcWindow = Environment.TickCount64;
            UpdateLive();
        }
        _rtcFrames++;
        var now = Environment.TickCount64;
        if (now - _rtcWindow >= 2000)
        {
            _rtcFps = _rtcFrames * 1000.0 / (now - _rtcWindow);
            _rtcFrames = 0;
            _rtcWindow = now;
            NoteStats(now);
        }
        Emit(_bitmap);
    }

    // ---- how the stream is doing: the LIVE badge's tooltip, and the log every 10 minutes ----------

    string _detail = "";
    long _statsAt;
    (long Packets, long Missing, long Recovered, long Skipped) _statsFrom;

    /// <summary>How many times the live video dropped and came back since this feed started.</summary>
    public int Gaps => _gaps;
    /// <summary>The longest of those gaps, in seconds.</summary>
    public double LongestGap => _longestGap;

    /// <summary>"Steady for 2 h 14 min", or "Dropped 2 times in 2 h 14 min, for 8 s at most"; empty in the first minute.</summary>
    public string GapsText
    {
        get
        {
            var t = TimeSpan.FromMilliseconds(_watched + (_watchingSince != 0 ? Environment.TickCount64 - _watchingSince : 0));
            if (t.TotalMinutes < 1) return _gaps == 0 ? "" : $"Dropped {(_gaps == 1 ? "once" : $"{_gaps} times")} so far, for {_longestGap:0.#} s at most";
            var span = t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{t.Minutes} min";
            return _gaps == 0 ? $"Steady for {span}" : $"Dropped {(_gaps == 1 ? "once" : $"{_gaps} times")} in {span}, for {_longestGap:0.#} s at most";
        }
    }

    /// <summary>The feed for one of this printer's cameras that someone is watching now; null if none is. Makes nothing.</summary>
    public static CameraFeed? Watched(string name) =>
        Shared.Values.FirstOrDefault(f => f._viewers.Count > 0
            && (f._name.Equals(name, StringComparison.OrdinalIgnoreCase) || f._name.Equals(name + " USB", StringComparison.OrdinalIgnoreCase)));

    /// <summary>"WebRTC H.264 · buffer 40 ms · 0.4% of packets missing, all recovered · 0 skips" (or MJPEG).</summary>
    public string Detail => _rtcLive ? _detail
        : _hold ? "WebRTC H.264 · reconnecting"
        : "MJPEG" + (_webRtc && App.Settings.CameraWebRtc ? " (while WebRTC connects or retries)" : "");

    void NoteStats(long now)
    {
        if (_rtc is not { } s) return;
        var st = s.Stats;
        var pct = st.Packets == 0 ? 0 : 100.0 * st.Missing / st.Packets;
        _detail = $"WebRTC H.264 · buffer {st.DelayMs:0} ms\n" +
                  $"Since connecting: {st.Packets:N0} packets, {pct:0.##}% late or lost, {st.Recovered:N0} of {st.Missing:N0} recovered\n" +
                  $"Skipped to a keyframe {st.Skipped}× (the picture holds still up to ~2 s each time)\n" +
                  $"Missing packets usually turn up after {st.RecoveryMs:0} ms";
        if (_statsAt == 0) { _statsAt = now; _statsFrom = (st.Packets, st.Missing, st.Recovered, st.Skipped); return; }
        if (now - _statsAt < 600_000) return;
        // Every 10 minutes, if anything went wrong: enough to tell a weak connection from a quiet one later.
        var (p0, m0, r0, k0) = _statsFrom;
        var (dp, dm, dr, dk) = (st.Packets - p0, st.Missing - m0, st.Recovered - r0, st.Skipped - k0);
        if (dm > 0 || dk > 0)
            Log.Info($"{_name} camera, last 10 min: {dp:N0} packets, {(dp == 0 ? 0 : 100.0 * dm / dp):0.##}% late or lost, " +
                     $"{dr:N0} of {dm:N0} recovered, skipped to a keyframe {dk}×; buffer {st.DelayMs:0} ms, missing packets turn up after {st.RecoveryMs:0} ms");
        _statsAt = now;
        _statsFrom = (st.Packets, st.Missing, st.Recovered, st.Skipped);
    }

    void OnRtcFailed(WebRtcSession s, string why)
    {
        if (s != _rtc) return;
        var wasLive = _rtcLive;
        var age = (Environment.TickCount64 - _sessionStart) / 60000.0;
        // The old session died while the second one was connecting: this printer keeps one session per camera.
        // Stop swapping, and reconnect as usual.
        if (_next != null) GiveUpSwapping(_next, "the printer closed the old session when the second opened");
        if (wasLive) _dropAt = Environment.TickCount64;
        StopRtc();
        // A session that showed pictures long enough and then ended is the printer's 60-minute limit (or a real
        // drop): try again at once. One that ended young keeps backing off, so a failing printer can't make a
        // fast retry loop.
        if (wasLive && Environment.TickCount64 - _liveSince >= HealthySession.TotalMilliseconds) _failures = 0;
        else _failures++;
        var delay = RetryDelay(_failures);
        // Once per outage: losing video that was showing, or the first failure of a fresh attempt.
        if (wasLive || _failures == 1)
            Log.Warn($"{_name} camera: WebRTC {why}" + (wasLive ? $" after {age:0.0} min" : "") +
                     $"; reconnecting in {delay.TotalSeconds:0} s" + (wasLive ? ", last picture held" : ""));
        if (_viewers.Count == 0) return;
        if (wasLive) Hold(); else _mjpeg.AddViewer(this, _width);
        UpdateLive();
        _retry = new DispatcherTimer { Interval = delay };
        _retry.Tick += (_, _) => { _retry?.Stop(); _retry = null; StartRtc(); };
        _retry.Start();
    }

    /// <summary>The waits between attempts: 1 s after a healthy session ends, then further apart.</summary>
    static TimeSpan RetryDelay(int failures) => TimeSpan.FromSeconds(failures switch
    {
        0 => 1, 1 => 2, 2 => 5, 3 => 15, 4 => 30, _ => 60
    });

    /// <summary>Keeps the last picture on screen while WebRTC reconnects; MJPEG takes over only after
    /// <see cref="HoldBeforeMjpeg"/>, so a short gap shows no change at all.</summary>
    void Hold()
    {
        _hold = true;
        _holdTimer?.Stop();
        _holdTimer = new DispatcherTimer { Interval = HoldBeforeMjpeg };
        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer?.Stop(); _holdTimer = null;
            _hold = false;
            if (_viewers.Count > 0 && !_rtcLive) { _mjpeg.AddViewer(this, _width); UpdateLive(); }
        };
        _holdTimer.Start();
    }

    void Emit(BitmapSource f)
    {
        LastFrame = f;
        FrameReady?.Invoke(f);
    }

    void UpdateLive()
    {
        var live = _viewers.Count > 0 && (_rtcLive || _mjpeg.IsLive || _hold);
        if (live == IsLive) return;
        IsLive = live;
        LiveChanged?.Invoke(live);
    }
}
