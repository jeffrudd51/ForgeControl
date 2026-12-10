using System.IO;
namespace ForgeControl.Services;

/// <summary>
/// Turns a printer camera's H.264 RTP packets (RFC 6184: single NAL, STAP-A, FU-A) into whole frames, the way a browser
/// does over Wi-Fi: packets are put back in order, a missing one is asked for again (RTCP NACK), and only complete
/// frames go to the decoder. A packet that never comes means the picture would smear until the next keyframe, so
/// instead it skips ahead to the next keyframe (asking the printer for one): the picture holds still for a moment
/// rather than turning to blocks. How long a gap may wait follows how long missing packets actually take to turn up
/// on this connection (a printer down the hall answers in milliseconds; one across the internet takes longer).
/// Thread-safe; <see cref="Tick"/> is called every ~20 ms.
/// </summary>
sealed class H264Receiver
{
    const int MaxNacks = 8;

    /// <summary>How long a missing packet usually takes to turn up (resent or just late), smoothed.</summary>
    double _recoveryMs = 80;
    public double RecoveryMs { get { lock (_lock) return _recoveryMs; } }
    /// <summary>How long a gap may wait for its resent packet before the frame is given up.</summary>
    double GiveUpMs => Math.Clamp(4 * _recoveryMs + 150, 400, 1500);
    double RenackMs => Math.Clamp(1.5 * _recoveryMs, 40, 400);

    sealed record Packet(uint Ts, bool Marker, byte[] Payload, long Arrived);

    readonly object _lock = new();
    readonly SortedDictionary<long, Packet> _buf = new();
    readonly Dictionary<long, (int Count, long Last, long First)> _nacked = new();
    long _highest = -1;          // highest extended sequence number seen
    long _next = -1;             // first packet of the next frame (once in step)
    bool _needKey = true;        // waiting for a keyframe (start, or after a frame was given up)
    long _blockedSince;          // when the frame at _next started waiting for a missing packet
    long _lastKeyRequest;

    readonly Action<IReadOnlyList<ushort>> _sendNack;
    readonly Action _requestKeyframe;

    /// <summary>A whole frame, Annex-B (start codes), ready for the decoder, in order. Raised under the receiver's lock: only queue it.</summary>
    public event Action<byte[], bool, uint>? Frame;

    // Counters for the log and the probe.
    public long Packets, Nacked, Recovered, TooLate, FramesOut, FramesGivenUp;

    public H264Receiver(Action<IReadOnlyList<ushort>> sendNack, Action requestKeyframe)
    {
        _sendNack = sendNack;
        _requestKeyframe = requestKeyframe;
    }

    /// <summary>The decoder choked: drop what's buffered as a reference and wait for the next keyframe.</summary>
    public void Resync()
    {
        lock (_lock) { _needKey = true; _next = -1; }
        KeyframeSoon(force: true);
    }

    public void OnPacket(ushort seq, uint ts, bool marker, byte[] payload)
    {
        var frames = new List<(byte[], bool, uint)>();
        var nack = new List<ushort>();
        lock (_lock)
        {
            Packets++;
            var ext = Extend(seq);
            var now = Environment.TickCount64;
            if (_buf.ContainsKey(ext) || (_next >= 0 && ext < _next && !_needKey))   // duplicate, or too late
            {
                if (_nacked.Remove(ext)) TooLate++;
                return;
            }
            if (_nacked.Remove(ext, out var n))
            {
                Recovered++;
                _recoveryMs = 0.85 * _recoveryMs + 0.15 * (now - n.First);
            }
            _buf[ext] = new Packet(ts, marker, payload, now);
            if (_highest >= 0 && ext > _highest + 1 && ext - _highest < 1000)
                for (var m = _highest + 1; m < ext; m++)
                    if (!_buf.ContainsKey(m)) { _nacked[m] = (1, now, now); nack.Add((ushort)m); Nacked++; }
            if (ext > _highest) _highest = ext;
            Drain(frames);
            // Handed over in order, under the lock (the handler only queues them for the decoder).
            foreach (var (f, key, fts) in frames) Frame?.Invoke(f, key, fts);
        }
        if (nack.Count > 0) _sendNack(nack);
    }

    /// <summary>Asks again for packets still missing, and gives a frame up when its gap has waited too long.</summary>
    public void Tick()
    {
        var frames = new List<(byte[], bool, uint)>();
        var nack = new List<ushort>();
        var wantKey = false;
        lock (_lock)
        {
            var now = Environment.TickCount64;
            foreach (var (seq, (count, last, first)) in _nacked.ToList())
            {
                if (_buf.ContainsKey(seq)) { _nacked.Remove(seq); continue; }
                if (count < MaxNacks && now - last >= RenackMs) { _nacked[seq] = (count + 1, now, first); nack.Add((ushort)seq); }
                else if (now - first > 3000) _nacked.Remove(seq);
            }
            if (!_needKey && _next >= 0 && _blockedSince > 0 && now - _blockedSince > GiveUpMs)
            {
                // The gap isn't coming back: skip to the next keyframe rather than decode a broken picture.
                FramesGivenUp++;
                // It waited longer than packets usually take here: the connection is slower than measured so far.
                _recoveryMs = Math.Min(400, _recoveryMs * 1.5);
                _needKey = true;
                _blockedSince = 0;
                Drain(frames);
            }
            wantKey = _needKey;
            // Keep the buffer small: anything over two seconds old is no use.
            foreach (var k in _buf.Where(kv => now - kv.Value.Arrived > 2000).Select(kv => kv.Key).ToList()) _buf.Remove(k);
            foreach (var (f, key, fts) in frames) Frame?.Invoke(f, key, fts);
        }
        if (nack.Count > 0) _sendNack(nack);
        if (wantKey) KeyframeSoon();
    }

    void KeyframeSoon(bool force = false)
    {
        var now = Environment.TickCount64;
        if (!force && now - Interlocked.Read(ref _lastKeyRequest) < 1000) return;
        Interlocked.Exchange(ref _lastKeyRequest, now);
        _requestKeyframe();
    }

    long Extend(ushort seq)
    {
        if (_highest < 0) return 65536 + seq;   // start away from 0 so seq - 1 never goes negative
        var ext = (_highest & ~0xFFFFL) | seq;
        if (ext < _highest - 32768) ext += 65536;
        else if (ext > _highest + 32768) ext -= 65536;
        return ext;
    }

    // ---- frames out (under the lock) ------------------------------------------------------

    void Drain(List<(byte[], bool, uint)> output)
    {
        while (true)
        {
            if (_needKey)
            {
                if (FindKeyframe() is not { } start) return;
                _needKey = false;
                _next = start;
                foreach (var k in _buf.Keys.Where(k => k < start).ToList()) _buf.Remove(k);
            }
            // The frame at _next: packets in a row up to its marker.
            var packets = new List<Packet>();
            var s = _next;
            while (_buf.TryGetValue(s, out var p))
            {
                packets.Add(p);
                if (p.Marker) break;
                s++;
            }
            if (packets.Count == 0 || !packets[^1].Marker)
            {
                // Missing a packet (or the rest hasn't arrived yet).
                if (_buf.Keys.Any(k => k > s) && _blockedSince == 0) _blockedSince = Environment.TickCount64;
                return;
            }
            _blockedSince = 0;
            for (var k = _next; k <= s; k++) _buf.Remove(k);
            _next = s + 1;
            var (frame, key) = Depacketize(packets);
            if (frame.Length > 0) { output.Add((frame, key, packets[0].Ts)); FramesOut++; }
        }
    }

    /// <summary>The first frame in the buffer that starts cleanly, is complete and holds a keyframe (IDR).</summary>
    long? FindKeyframe()
    {
        foreach (var (seq, p) in _buf)
        {
            if (!StartsFrame(seq, p)) continue;
            var packets = new List<Packet>();
            var s = seq;
            while (_buf.TryGetValue(s, out var q) && q.Ts == p.Ts)
            {
                packets.Add(q);
                if (q.Marker) break;
                s++;
            }
            if (packets.Count > 0 && packets[^1].Marker && packets.Any(HasIdr)) return seq;
        }
        return null;
    }

    /// <summary>Is this the first packet of its frame? The one before it ended a frame, or this one begins a NAL unit.</summary>
    bool StartsFrame(long seq, Packet p)
    {
        if (_buf.TryGetValue(seq - 1, out var prev)) return prev.Marker || prev.Ts != p.Ts;
        if (p.Payload.Length < 2) return false;
        var type = p.Payload[0] & 0x1F;
        return type is >= 1 and <= 24 || (type == 28 && (p.Payload[1] & 0x80) != 0);
    }

    static bool HasIdr(Packet p)
    {
        var b = p.Payload;
        if (b.Length < 2) return false;
        var type = b[0] & 0x1F;
        if (type == 5) return true;
        if (type == 28) return (b[1] & 0x1F) == 5;
        if (type == 24)
            for (var i = 1; i + 2 < b.Length;)
            {
                var size = (b[i] << 8) | b[i + 1];
                if (i + 2 < b.Length && (b[i + 2] & 0x1F) == 5) return true;
                i += 2 + size;
            }
        return false;
    }

    static readonly byte[] StartCode = [0, 0, 0, 1];

    static (byte[] Frame, bool Key) Depacketize(List<Packet> packets)
    {
        using var ms = new MemoryStream();
        var key = false;
        foreach (var p in packets)
        {
            var b = p.Payload;
            if (b.Length < 1) continue;
            var type = b[0] & 0x1F;
            if (type is >= 1 and <= 23)
            {
                ms.Write(StartCode);
                ms.Write(b);
                key |= type == 5;
            }
            else if (type == 24)   // STAP-A: several small NAL units (SPS, PPS…)
            {
                for (var i = 1; i + 2 <= b.Length;)
                {
                    var size = (b[i] << 8) | b[i + 1];
                    i += 2;
                    if (size == 0 || i + size > b.Length) break;
                    ms.Write(StartCode);
                    ms.Write(b, i, size);
                    key |= (b[i] & 0x1F) == 5;
                    i += size;
                }
            }
            else if (type == 28 && b.Length > 2)   // FU-A: one NAL unit split over several packets
            {
                if ((b[1] & 0x80) != 0)
                {
                    ms.Write(StartCode);
                    ms.WriteByte((byte)((b[0] & 0xE0) | (b[1] & 0x1F)));
                    key |= (b[1] & 0x1F) == 5;
                }
                ms.Write(b, 2, b.Length - 2);
            }
        }
        return (ms.ToArray(), key);
    }

    /// <summary>An RTCP generic NACK (RFC 4585) for these sequence numbers: PID + a bitmask of the 16 after it.</summary>
    public static byte[] NackPacket(uint senderSsrc, uint mediaSsrc, IReadOnlyList<ushort> missing) =>
        Build(senderSsrc, mediaSsrc, NackItems(missing));

    /// <summary>The same NACK as one report per (PID, bitmask) item: what SIPSorcery's feedback type can carry.</summary>
    public static IEnumerable<byte[]> NackReports(uint senderSsrc, uint mediaSsrc, IReadOnlyList<ushort> missing) =>
        NackItems(missing).Select(item => Build(senderSsrc, mediaSsrc, [item]));

    static List<(ushort Pid, ushort Blp)> NackItems(IReadOnlyList<ushort> missing)
    {
        var fci = new List<(ushort Pid, ushort Blp)>();
        foreach (var seq in missing.Distinct().OrderBy(x => x))
        {
            if (fci.Count > 0)
            {
                var (pid, blp) = fci[^1];
                var d = (ushort)(seq - pid);
                if (d is >= 1 and <= 16) { fci[^1] = (pid, (ushort)(blp | (1 << (d - 1)))); continue; }
            }
            fci.Add((seq, 0));
        }
        return fci;
    }

    static byte[] Build(uint senderSsrc, uint mediaSsrc, List<(ushort Pid, ushort Blp)> fci)
    {
        var buf = new byte[12 + 4 * fci.Count];
        buf[0] = 0x81;               // V=2, FMT=1 (generic NACK)
        buf[1] = 205;                // RTPFB
        var len = 2 + fci.Count;     // length in 32-bit words, minus one
        buf[2] = (byte)(len >> 8); buf[3] = (byte)len;
        Put32(buf, 4, senderSsrc);
        Put32(buf, 8, mediaSsrc);
        for (var i = 0; i < fci.Count; i++)
        {
            var o = 12 + 4 * i;
            buf[o] = (byte)(fci[i].Pid >> 8); buf[o + 1] = (byte)fci[i].Pid;
            buf[o + 2] = (byte)(fci[i].Blp >> 8); buf[o + 3] = (byte)fci[i].Blp;
        }
        return buf;
    }

    static void Put32(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
    }
}
