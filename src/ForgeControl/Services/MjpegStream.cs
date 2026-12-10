using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// Plays a camera-streamer MJPEG stream (multipart/x-mixed-replace with Content-Length per part).
/// Frames are decoded off the UI thread; if the UI is still drawing the last frame, newer ones replace it.
/// </summary>
public sealed class MjpegStream : IDisposable
{
    readonly Uri _url;
    readonly SynchronizationContext _ui;
    CancellationTokenSource? _cts;
    BitmapSource? _latest;
    int _postPending;

    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Width frames are decoded at. Lower is lighter on CPU and memory.</summary>
    public int DecodeWidth { get; set; } = 1280;
    public bool IsRunning => _cts != null;
    public double Fps { get; private set; }

    public event Action<BitmapSource>? FrameReady;
    public event Action<bool>? LiveChanged;

    /// <summary>The most recent frame, so a viewer that joins a running stream shows a picture straight away.</summary>
    public BitmapSource? LastFrame { get; private set; }
    public bool IsLive { get; private set; }

    MjpegStream(Uri url)
    {
        _url = url;
        _ui = SynchronizationContext.Current ?? new SynchronizationContext();
        FrameReady += f => LastFrame = f;
        LiveChanged += live => { IsLive = live; if (!live) LastFrame = null; };
    }

    // ---- one connection per camera, shared by every viewer ------------------------------
    // The printer encodes a separate stream for each connection and can't keep up with several,
    // so two cards for the same printer, or a card plus its pop-out window, share one.

    static readonly Dictionary<Uri, MjpegStream> Shared = new();
    readonly Dictionary<object, int> _viewers = new();

    /// <summary>The shared stream for a camera URL (UI thread).</summary>
    public static MjpegStream For(Uri url)
    {
        if (!Shared.TryGetValue(url, out var s)) Shared[url] = s = new MjpegStream(url);
        return s;
    }

    /// <summary>A viewer starts watching; frames are decoded at the widest any viewer needs.</summary>
    public void AddViewer(object viewer, int decodeWidth)
    {
        _viewers[viewer] = decodeWidth;
        DecodeWidth = _viewers.Values.Max();
        Start();
    }

    /// <summary>A viewer stops watching; the connection closes when nobody is.</summary>
    public void RemoveViewer(object viewer)
    {
        if (!_viewers.Remove(viewer)) return;
        if (_viewers.Count == 0) { Stop(); IsLive = false; LastFrame = null; }
        else DecodeWidth = _viewers.Values.Max();
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(() => RunAsync(ct));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var resp = await Http.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                await using var raw = await resp.Content.ReadAsStreamAsync(ct);
                var s = new BufferedStream(raw, 256 * 1024);
                await ReadPartsAsync(s, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch { /* reconnect below */ }

            // Stopped on purpose (a newer connection may already be live): stay quiet.
            if (ct.IsCancellationRequested) break;
            _ui.Post(_ => LiveChanged?.Invoke(false), null);
            try { await Task.Delay(3000, ct); } catch { break; }
        }
    }

    async Task ReadPartsAsync(Stream s, CancellationToken ct)
    {
        var frames = 0;
        var windowStart = Environment.TickCount64;
        var announced = false;

        while (!ct.IsCancellationRequested)
        {
            // Part headers: "--frame", "Content-Type: image/jpeg", "Content-Length: N", ""
            int length = -1;
            string? line;
            var sawHeader = false;
            while ((line = await ReadLineAsync(s, ct)) != null)
            {
                if (line.Length == 0) { if (sawHeader) break; continue; }
                sawHeader = true;
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line.AsSpan(15).Trim(), out var n))
                    length = n;
            }
            if (line == null) return;
            if (length <= 0 || length > 20_000_000) throw new InvalidDataException("Bad MJPEG part");

            var jpeg = new byte[length];
            await s.ReadExactlyAsync(jpeg, ct);

            var bmp = Decode(jpeg);
            if (bmp == null) continue;

            if (!announced) { announced = true; _ui.Post(_ => LiveChanged?.Invoke(true), null); }

            frames++;
            var now = Environment.TickCount64;
            if (now - windowStart >= 2000)
            {
                Fps = frames * 1000.0 / (now - windowStart);
                frames = 0;
                windowStart = now;
            }

            Interlocked.Exchange(ref _latest, bmp);
            if (Interlocked.Exchange(ref _postPending, 1) == 0)
            {
                _ui.Post(_ =>
                {
                    Interlocked.Exchange(ref _postPending, 0);
                    var f = Interlocked.Exchange(ref _latest, null);
                    if (f != null && _cts != null) FrameReady?.Invoke(f);
                }, null);
            }
        }
    }

    BitmapSource? Decode(byte[] jpeg)
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (DecodeWidth > 0) img.DecodePixelWidth = DecodeWidth;
            img.StreamSource = new MemoryStream(jpeg, writable: false);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    static async Task<string?> ReadLineAsync(Stream s, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        while (true)
        {
            var n = await s.ReadAsync(one, ct);
            if (n == 0) return sb.Length > 0 ? sb.ToString() : null;
            var c = (char)one[0];
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            sb.Append(c);
            if (sb.Length > 1024) throw new InvalidDataException("Header line too long");
        }
    }

    public void Dispose() => Stop();
}
