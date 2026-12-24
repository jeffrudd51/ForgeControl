using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace ForgeControl.Services;

/// <summary>
/// One WebRTC connection to a printer's camera (the U1 firmware's camera service at /webcam/webrtc): the printer
/// sends H.264 over RTP, decoded here with Windows' own decoder. Receive-only; nothing is sent to the printer except
/// the connection set-up, keyframe requests and keep-alive replies.
/// Events come from background threads. <see cref="Failed"/> is raised at most once; a session is never restarted.
/// </summary>
sealed class WebRtcSession : IDisposable
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>Longest wait for the first picture (connecting takes 5–8 s, then up to a keyframe interval).</summary>
    static readonly TimeSpan FirstPictureTimeout = TimeSpan.FromSeconds(25);
    /// <summary>No video for this long once it was flowing = the connection is gone.</summary>
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(6);

    static readonly double SimLoss = double.TryParse(Environment.GetEnvironmentVariable("FORGECONTROL_SIM_LOSS"), out var l) ? l : 0;
    static readonly int SimJitter = int.TryParse(Environment.GetEnvironmentVariable("FORGECONTROL_SIM_JITTER"), out var j) ? j : 0;

    readonly string _url;
    readonly CancellationTokenSource _cts = new();
    readonly BlockingCollection<(byte[] Frame, uint Ts, bool Key)> _queue = new(boundedCapacity: 120);
    RTCPeerConnection? _pc;
    H264Decoder? _decoder;
    int _failed;
    uint _remoteSsrc;
    long _lastFrameTicks;
    volatile bool _gotPicture;
    int _decodeErrors;
    int _overflow;   // the queue filled up: throw away the waiting frames and start clean at the next keyframe
    readonly H264Receiver _rx;
    Timer? _tick;

    /// <summary>A decoded picture (decoder thread). Hand it back with <see cref="Return"/> once drawn.</summary>
    public event Action<DecodedFrame>? Frame;
    /// <summary>Why the session ended (any thread).</summary>
    public event Action<string>? Failed;

    public WebRtcSession(string host, int webPort, string path = "webcam")
    {
        _url = $"http://{host}:{webPort}/{path}/webrtc";
        // Packets → whole frames, in order: missing ones are asked for again (NACK), and a frame that can't be
        // completed is skipped up to the next keyframe instead of being decoded into blocks and smears.
        _rx = new H264Receiver(SendNack, RequestKeyframe);
        _rx.Frame += (frame, key, ts) =>
        {

            Interlocked.Exchange(ref _lastFrameTicks, Environment.TickCount64);
            if (_queue.IsAddingCompleted) return;
            if (!_queue.TryAdd((frame, ts, key)))
            {
                // The decoder fell behind (the PC paused for a moment, say). Throw away the frames that are
                // waiting and start clean at the next keyframe: the stream carries on instead of ending.
                while (_queue.TryTake(out _)) { }
                Interlocked.Exchange(ref _overflow, 1);
                RequestKeyframe();
            }
        };
    }

    public void Start()
    {
        var ct = _cts.Token;
        _tick = new Timer(_ => { try { _rx.Tick(); } catch { } }, null, 20, 20);
        Task.Run(() => ConnectAsync(ct));
        new Thread(() => DecodeLoop(ct)) { IsBackground = true, Name = "WebRTC decode" }.Start();
    }

    public void Return(DecodedFrame frame) => _decoder?.Return(frame);

    volatile bool _half;
    /// <summary>Half-size pictures (cards); full size for pop-outs.</summary>
    public bool Half
    {
        get => _half;
        set { _half = value; if (_decoder is { } d) d.Half = value; }
    }

    async Task<JsonNode?> PostAsync(object body, CancellationToken ct)
    {
        using var r = await Http.PostAsJsonAsync(_url, body, ct);
        r.EnsureSuccessStatusCode();
        var text = await r.Content.ReadAsStringAsync(ct);
        return text.Length > 0 ? JsonNode.Parse(text) : null;
    }

    async Task ConnectAsync(CancellationToken ct)
    {
        try
        {
            // 1. The printer makes the offer (no STUN: printers are reached on the LAN or over Tailscale).
            var offer = await PostAsync(new { type = "request", iceServers = Array.Empty<object>(), keepAlive = true }, ct)
                        ?? throw new InvalidOperationException("the printer sent no offer");
            var id = offer["id"]?.ToString() ?? throw new InvalidOperationException("the offer has no id");
            var sdp = offer["sdp"]?.ToString() ?? throw new InvalidOperationException("the offer has no SDP");

            var pc = new RTCPeerConnection(new RTCConfiguration());
            _pc = pc;
            var h264 = new VideoFormat(VideoCodecsEnum.H264, 96, 90000, "packetization-mode=1;profile-level-id=42e01f;level-asymmetry-allowed=1");
            pc.addTrack(new MediaStreamTrack(SDPMediaTypesEnum.video, false,
                new List<SDPAudioVideoMediaFormat> { new(h264) }, MediaStreamStatusEnum.RecvOnly));

            // Our own reassembly (SIPSorcery's assumes packets arrive in order; over Wi-Fi some don't).
            pc.OnRtpPacketReceived += (_, media, pkt) =>
            {
                if (media != SDPMediaTypesEnum.video) return;
                _remoteSsrc = pkt.Header.SyncSource;
                var (seq, ts, marker, payload) = (pkt.Header.SequenceNumber, pkt.Header.Timestamp, pkt.Header.MarkerBit == 1, pkt.Payload);
                // Testing a bad connection on purpose (FORGECONTROL_SIM_LOSS=% dropped, FORGECONTROL_SIM_JITTER=ms of
                // random delay): a dropped packet is really asked for again, so the printer's resending is tested too.
                if (SimLoss > 0 && Random.Shared.NextDouble() * 100 < SimLoss) return;
                if (SimJitter > 0)
                {
                    Task.Delay(Random.Shared.Next(SimJitter)).ContinueWith(_ => _rx.OnPacket(seq, ts, marker, payload), TaskScheduler.Default);
                    return;
                }
                _rx.OnPacket(seq, ts, marker, payload);
            };
            // The printer opens a "keepalive" channel and closes the stream if its pings go unanswered.
            pc.ondatachannel += dc => dc.onmessage += (c, _, _) => { try { c.send("pong"); } catch { } };
            pc.onconnectionstatechange += s =>
            {
                if (s is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed) Fail($"connection {s}");
            };
            pc.onicecandidate += c =>
            {
                if (c == null || ct.IsCancellationRequested) return;
                _ = PostAsync(new
                {
                    type = "remote_candidate", id,
                    candidates = new[] { new { candidate = "candidate:" + c.candidate, sdpMid = c.sdpMid ?? "video", sdpMLineIndex = c.sdpMLineIndex } }
                }, ct).ContinueWith(_ => { }, TaskScheduler.Default);
            };

            var set = pc.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = sdp });
            if (set != SetDescriptionResultEnum.OK) throw new InvalidOperationException($"the printer's offer was refused ({set})");
            var answer = pc.createAnswer();
            await pc.setLocalDescription(answer);
            await PostAsync(new { type = "answer", id, sdp = answer.sdp }, ct);

            await WatchAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) { Fail(e is HttpRequestException h && h.StatusCode == System.Net.HttpStatusCode.NotFound
            ? "this printer has no WebRTC camera" : e.Message); }
    }

    /// <summary>How long this PC held up the half-second look at the video (ms), 0 when it was about on time.</summary>
    internal static long HeldUp(long sinceLastLook) => sinceLastLook > 1500 ? sinceLastLook - 500 : 0;

    /// <summary>Asks for a keyframe until the first picture shows, and notices when video stops.</summary>
    async Task WatchAsync(CancellationToken ct)
    {
        var started = Environment.TickCount64;
        var looked = started;
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(500, ct);
            var now = Environment.TickCount64;
            var held = HeldUp(now - looked);
            looked = now;
            if (held > 0)
            {
                // The whole PC stood still, not the camera: give the video that long again before calling it gone.
                started += held;
                Interlocked.Add(ref _lastFrameTicks, Math.Min(held, Math.Max(0, now - Interlocked.Read(ref _lastFrameTicks))));
            }
            if (!_gotPicture)
            {
                if (now - started > FirstPictureTimeout.TotalMilliseconds) { Fail("no picture"); return; }
                RequestKeyframe();
            }
            else if (now - Interlocked.Read(ref _lastFrameTicks) > StallTimeout.TotalMilliseconds) { Fail("video stopped"); return; }
        }
    }

    void SendNack(IReadOnlyList<ushort> missing)
    {
        try
        {
            // Through SIPSorcery's feedback path (encrypted like the rest of the session: a raw RTCP packet isn't,
            // and the printer ignores it), one report per lost range.
            if (_pc == null || _remoteSsrc == 0) return;
            var me = _pc.VideoStream?.LocalTrack?.Ssrc ?? 1;
            foreach (var report in H264Receiver.NackReports(me, _remoteSsrc, missing))
                _pc.SendRtcpFeedback(SDPMediaTypesEnum.video, new RTCPFeedback(report));
        }
        catch { /* not connected yet */ }
    }

    void RequestKeyframe()
    {
        try
        {
            if (_pc != null && _remoteSsrc != 0)
                _pc.SendRtcpFeedback(SDPMediaTypesEnum.video, new RTCPFeedback(1, _remoteSsrc, PSFBFeedbackTypesEnum.PLI));
        }
        catch { /* not connected yet */ }
    }

    void DecodeLoop(CancellationToken ct)
    {
        try
        {
            using var dec = new H264Decoder { Half = _half };
            _decoder = dec;
            dec.Half = _half;   // in case it changed while the decoder was being made
            var needKey = false;
            foreach (var (au, ts, key) in _queue.GetConsumingEnumerable(ct))
            {
                // Frames were dropped while we were behind: drop the decoder's state too, and wait for a keyframe.
                if (Interlocked.Exchange(ref _overflow, 0) != 0) { dec.Flush(); _rx.Resync(); needKey = true; }
                // Frames that slipped into the queue between the drain and the flush are no keyframe: skip them,
                // or the decoder smears and counts up errors until the session ends.
                if (needKey)
                {
                    if (!key) continue;
                    needKey = false;
                }
                DecodedFrame? f;
                try { f = dec.Decode(au); }
                catch (Exception e)
                {
                    // A frame the decoder can't use: start clean from the next keyframe. The frames already in
                    // the queue are no keyframe either, so skip them too, or each one counts as another error.
                    if (++_decodeErrors > 30) { Fail($"decoder: {e.Message}"); return; }
                    dec.Flush();
                    _rx.Resync();
                    needKey = true;
                    continue;
                }
                if (f == null) continue;
                _gotPicture = true;
                _decodeErrors = 0;
                if (!WaitForPlayout(ts, ct)) { dec.Return(f); continue; }
                Frame?.Invoke(f);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Fail($"decoder: {e.Message}"); }
    }

    // ---- even play-out --------------------------------------------------------------------
    // Frames are shown when their camera timestamp says, plus a small delay, instead of as they arrive: packets that
    // were held up on the way then don't turn into a stall followed by a burst. The delay grows when frames arrive
    // late and shrinks back while they're on time (to ~30 ms on a good connection), like a browser's jitter buffer.

    const double MinDelayMs = 30, MaxDelayMs = 800;
    double _delayMs = 60;
    double? _baseMs;           // our clock minus the camera's, in ms
    long _tsExt = -1;
    uint _lastTs;

    /// <summary>The play-out delay now (ms).</summary>
    public double DelayMs => Volatile.Read(ref _delayMs);

    /// <summary>Waits until this frame's time to show. False when the session is closing.</summary>
    bool WaitForPlayout(uint ts, CancellationToken ct)
    {
        _tsExt = _tsExt < 0 ? ts : _tsExt + (int)(ts - _lastTs);   // 32-bit 90 kHz clock, unwrapped
        _lastTs = ts;
        var tsMs = _tsExt / 90.0;
        var now = (double)Environment.TickCount64;
        _baseMs ??= now - tsMs;
        var wait = _baseMs.Value + tsMs + _delayMs - now;
        if (wait > _delayMs)
        {
            // Earlier than the delay allows: the clocks drifted (or the stream restarted). Line them up again.
            _baseMs -= wait - _delayMs;
            wait = _delayMs;
        }
        else if (wait < -2000) { _baseMs = now - tsMs; wait = 0; }   // after a long gap: start over
        if (wait < 0)
        {
            // Late: hold a little more from now on.
            Volatile.Write(ref _delayMs, Math.Min(MaxDelayMs, _delayMs - wait * 0.5));
            return !ct.IsCancellationRequested;
        }
        Volatile.Write(ref _delayMs, Math.Max(MinDelayMs, _delayMs - 0.3));
        return !ct.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Min(wait, 800)));
    }

    // ---- counters for the LIVE badge and the log ----------------------------------------------

    /// <summary>Packets, missing, recovered, skipped-to-keyframe so far; how long missing packets take; the delay.</summary>
    public (long Packets, long Missing, long Recovered, long Skipped, double RecoveryMs, double DelayMs) Stats =>
        (_rx.Packets, _rx.Nacked, _rx.Recovered, _rx.FramesGivenUp, _rx.RecoveryMs, DelayMs);

    void Fail(string why)
    {
        if (Interlocked.Exchange(ref _failed, 1) != 0) return;
        _queue.CompleteAdding();
        Failed?.Invoke(why);
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _failed, 1);
        _cts.Cancel();
        _tick?.Dispose();
        try { _queue.CompleteAdding(); } catch { }
        try { _pc?.close(); } catch { }
    }
}
