using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace ForgeControl.Services;

/// <summary>A decoded picture: Bgr32 pixels, rows packed (stride = Width × 4). Give it back with
/// <see cref="H264Decoder.Return"/> once drawn, so its buffer is reused.</summary>
public sealed record DecodedFrame(int Width, int Height, byte[] Pixels);

/// <summary>
/// Decodes an H.264 stream (Annex-B access units, one per call) into Bgr32 pictures with Windows' own
/// H.264 decoder (Media Foundation's decoder MFT, part of every Windows 10/11 install), in low-latency mode so each
/// frame comes out as soon as it goes in. Not thread-safe: use one decoder per stream, from one thread.
/// </summary>
public sealed class H264Decoder : IDisposable
{
    IMFTransform? _mft;
    IMFSample? _outSample;
    IMFMediaBuffer? _outBuffer;
    bool _outputSet;
    int _width, _height, _stride;
    bool _fullRange;
    uint _outSize;
    long _time;
    readonly ConcurrentBag<byte[]> _pool = new();

    /// <summary>Pictures come out at half width and height (a quarter of the work): for small views.</summary>
    public bool Half { get; set; }

    /// <summary>Hands a drawn frame's buffer back for reuse (any thread).</summary>
    public void Return(DecodedFrame frame)
    {
        if (_pool.Count < 4) _pool.Add(frame.Pixels);
    }

    /// <summary>Size of the pictures coming out (0 until the first keyframe).</summary>
    public int Width => _width;
    public int Height => _height;
    /// <summary>True when the stream uses the full 0–255 range (camera encoders often do), false for video range.</summary>
    public bool FullRange => _fullRange;

    static H264Decoder() => Check(MFStartup(0x00020070, 1 /* MFSTARTUP_LITE */));

    public H264Decoder()
    {
        var type = Type.GetTypeFromCLSID(new Guid("62CE7E72-4C71-4d20-B15D-452831A87D9D"), throwOnError: true)!;
        _mft = (IMFTransform)Activator.CreateInstance(type)!;
        if (_mft.GetAttributes(out var attrs) >= 0 && attrs != null)
        {
            attrs.SetUINT32(MF_LOW_LATENCY, 1);
            Marshal.ReleaseComObject(attrs);
        }
        Check(MFCreateMediaType(out var input));
        try
        {
            input.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            input.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264);
            input.SetUINT32(MF_MT_INTERLACE_MODE, 2 /* progressive */);
            Check(_mft.SetInputType(0, input, 0));
        }
        finally { Marshal.ReleaseComObject(input); }
        TrySetOutputType();
        _mft.ProcessMessage(0x10000000 /* NOTIFY_BEGIN_STREAMING */, 0);
        _mft.ProcessMessage(0x10000003 /* NOTIFY_START_OF_STREAM */, 0);
    }

    /// <summary>Feeds one access unit; returns the picture it produced, or null if none came out yet
    /// (no keyframe seen, or the decoder is still taking in the stream's headers).</summary>
    public DecodedFrame? Decode(byte[] accessUnit)
    {
        var mft = _mft ?? throw new ObjectDisposedException(nameof(H264Decoder));
        Check(MFCreateMemoryBuffer((uint)accessUnit.Length, out var buf));
        Check(MFCreateSample(out var sample));
        try
        {
            Check(buf.Lock(out var p, out _, out _));
            Marshal.Copy(accessUnit, 0, p, accessUnit.Length);
            buf.Unlock();
            buf.SetCurrentLength((uint)accessUnit.Length);
            sample.AddBuffer(buf);
            sample.SetSampleTime(_time);
            sample.SetSampleDuration(333_333);
            _time += 333_333;

            DecodedFrame? picture = null;
            var hr = mft.ProcessInput(0, sample, 0);
            if (hr == MF_E_NOTACCEPTING)
            {
                picture = Drain();
                hr = mft.ProcessInput(0, sample, 0);
            }
            Check(hr);
            var newer = Drain();
            if (newer == null) return picture;
            if (picture != null) Return(picture);
            return newer;
        }
        finally
        {
            Marshal.ReleaseComObject(sample);
            Marshal.ReleaseComObject(buf);
        }
    }

    /// <summary>Throws away anything half-decoded (after lost packets), so the next keyframe starts clean.</summary>
    public void Flush() => _mft?.ProcessMessage(0 /* COMMAND_FLUSH */, 0);

    DecodedFrame? Drain()
    {
        DecodedFrame? last = null;
        while (true)
        {
            if (!_outputSet && !TrySetOutputType()) return last;
            _outBuffer!.SetCurrentLength(0);
            var db = new MFT_OUTPUT_DATA_BUFFER { dwStreamID = 0, pSample = Marshal.GetIUnknownForObject(_outSample!) };
            var hr = _mft!.ProcessOutput(0, 1, ref db, out _);
            Marshal.Release(db.pSample);
            if (db.pEvents != 0) Marshal.Release(db.pEvents);
            if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT) return last;
            if (hr == MF_E_TRANSFORM_STREAM_CHANGE) { _outputSet = false; continue; }
            Check(hr);
            var frame = Convert();
            if (frame != null) { if (last != null) Return(last); last = frame; }
        }
    }

    bool TrySetOutputType()
    {
        for (uint i = 0; ; i++)
        {
            if (_mft!.GetOutputAvailableType(0, i, out var t) < 0 || t == null) return false;
            try
            {
                if (t.GetGUID(MF_MT_SUBTYPE, out var sub) < 0 || sub != MFVideoFormat_NV12) continue;
                if (_mft.SetOutputType(0, t, 0) < 0) return false;
                t.GetUINT64(MF_MT_FRAME_SIZE, out var size);
                _width = (int)(size >> 32);
                _height = (int)(size & 0xFFFFFFFF);
                _fullRange = t.GetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, out var range) >= 0 && range == 1 /* 0_255 */;
                _stride = t.GetUINT32(MF_MT_DEFAULT_STRIDE, out var stride) >= 0 && (int)stride >= _width ? (int)stride : _width;
                // 1080p is coded as 1088 rows; the visible part is the "minimum display aperture".
                var area = new byte[16];
                if (t.GetBlob(MF_MT_MINIMUM_DISPLAY_APERTURE, area, 16, out var got) >= 0 && got >= 16)
                {
                    var cx = BitConverter.ToInt32(area, 8);
                    var cy = BitConverter.ToInt32(area, 12);
                    if (cx > 0 && cx <= _width) _width = cx;
                    if (cy > 0 && cy <= _height) _height = cy;
                }
                Check(_mft.GetOutputStreamInfo(0, out var info));
                _outSize = Math.Max(info.cbSize, (uint)(_stride * ((_height + 15) & ~15) * 3 / 2));
                if (_outSample != null) Marshal.ReleaseComObject(_outSample);
                if (_outBuffer != null) Marshal.ReleaseComObject(_outBuffer);
                Check(MFCreateSample(out _outSample));
                Check(MFCreateMemoryBuffer(_outSize, out _outBuffer));
                _outSample.AddBuffer(_outBuffer);
                _outputSet = true;
                return true;
            }
            finally { Marshal.ReleaseComObject(t); }
        }
    }

    /// <summary>NV12 (BT.601, full or video range) to Bgr32, rows in parallel.</summary>
    unsafe DecodedFrame? Convert()
    {
        if (_width <= 0 || _height <= 0) return null;
        Check(_outBuffer!.Lock(out var p, out _, out var len));
        try
        {
            var stride = _stride;
            var planeRows = (int)(len * 2 / 3 / (uint)stride);   // includes the coded padding rows
            if (planeRows < _height) return null;
            var half = Half;
            int w = half ? _width / 2 : _width, h = half ? _height / 2 : _height;
            byte[]? bgra;
            while (_pool.TryTake(out bgra) && bgra.Length != w * h * 4) { }
            if (bgra == null || bgra.Length != w * h * 4) bgra = new byte[w * h * 4];
            var yBase = (byte*)p;
            var uvBase = yBase + (long)stride * planeRows;
            // Fixed-point BT.601 (x256): video range stretches 16–235 to 0–255, full range uses the values as they are.
            int yOff, yMul, rv, gu, gv, bu;
            if (_fullRange) { yOff = 0; yMul = 256; rv = 359; gu = 88; gv = 183; bu = 454; }
            else { yOff = 16; yMul = 298; rv = 409; gu = 100; gv = 208; bu = 516; }
            fixed (byte* outBase = bgra)
            {
                var o = (nint)outBase; var yb = (nint)yBase; var uvb = (nint)uvBase;
                if (half)
                {
                    // One output pixel per 2×2 block: the four lumas averaged, with that block's own chroma pair.
                    Parallel.For(0, h, row =>
                    {
                        var y0 = (byte*)yb + (long)row * 2 * stride;
                        var y1 = y0 + stride;
                        var uvRow = (byte*)uvb + (long)row * stride;
                        var dst = (byte*)o + (long)row * w * 4;
                        for (var x = 0; x < w; x++)
                        {
                            var x2 = x * 2;
                            var yy = (y0[x2] + y0[x2 + 1] + y1[x2] + y1[x2 + 1] + 2) >> 2;
                            var c = yMul * (yy - yOff) + 128;
                            var d = uvRow[x2] - 128;
                            var e = uvRow[x2 + 1] - 128;
                            dst[0] = Clip((c + bu * d) >> 8);
                            dst[1] = Clip((c - gu * d - gv * e) >> 8);
                            dst[2] = Clip((c + rv * e) >> 8);
                            dst[3] = 255;
                            dst += 4;
                        }
                    });
                }
                else Parallel.For(0, h / 2, pair =>
                {
                    var uvRow = (byte*)uvb + (long)pair * stride;
                    for (var r = 0; r < 2; r++)
                    {
                        var row = pair * 2 + r;
                        var yRow = (byte*)yb + (long)row * stride;
                        var dst = (byte*)o + (long)row * w * 4;
                        for (var x = 0; x < w; x++)
                        {
                            var c = yMul * (yRow[x] - yOff) + 128;
                            var d = uvRow[x & ~1] - 128;
                            var e = uvRow[x | 1] - 128;
                            dst[0] = Clip((c + bu * d) >> 8);
                            dst[1] = Clip((c - gu * d - gv * e) >> 8);
                            dst[2] = Clip((c + rv * e) >> 8);
                            dst[3] = 255;
                            dst += 4;
                        }
                    }
                });
            }
            return new DecodedFrame(w, h, bgra);
        }
        finally { _outBuffer.Unlock(); }
    }

    static byte Clip(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

    public void Dispose()
    {
        if (_mft == null) return;
        try { _mft.ProcessMessage(0x10000001 /* NOTIFY_END_STREAMING */, 0); } catch { }
        if (_outSample != null) Marshal.ReleaseComObject(_outSample);
        if (_outBuffer != null) Marshal.ReleaseComObject(_outBuffer);
        Marshal.ReleaseComObject(_mft);
        _mft = null; _outSample = null; _outBuffer = null;
    }

    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    // ---- Media Foundation interop (only the slots used are typed; the rest keep the vtable order) ----

    const int MF_E_NOTACCEPTING = unchecked((int)0xC00D36B5);
    const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);
    const int MF_E_TRANSFORM_STREAM_CHANGE = unchecked((int)0xC00D6D61);

    static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    static readonly Guid MF_MT_MINIMUM_DISPLAY_APERTURE = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    static readonly Guid MF_MT_VIDEO_NOMINAL_RANGE = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    static readonly Guid MF_LOW_LATENCY = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_NV12 = new("3231564E-0000-0010-8000-00AA00389B71");

    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IMFMediaType type);
    [DllImport("mfplat.dll")] static extern int MFCreateSample(out IMFSample sample);
    [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(uint maxLength, out IMFMediaBuffer buffer);

    [StructLayout(LayoutKind.Sequential)]
    struct MFT_OUTPUT_DATA_BUFFER { public uint dwStreamID; public nint pSample; public uint dwStatus; public nint pEvents; }

    [StructLayout(LayoutKind.Sequential)]
    struct MFT_OUTPUT_STREAM_INFO { public uint dwFlags; public uint cbSize; public uint cbAlignment; }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        void A00(); void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09();
        void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17();
        [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void A00(); void A01(); void A02(); void A03();
        [PreserveSig] int GetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
        [PreserveSig] int GetUINT64([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
        void A06();
        [PreserveSig] int GetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, out Guid value);
        void A08(); void A09(); void A10(); void A11();
        [PreserveSig] int GetBlob([In, MarshalAs(UnmanagedType.LPStruct)] Guid key,
            [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] buf, uint size, out uint written);
        void A13(); void A14(); void A15(); void A16(); void A17();
        [PreserveSig] int SetUINT32([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
        void A19(); void A20();
        [PreserveSig] int SetGUID([In, MarshalAs(UnmanagedType.LPStruct)] Guid key, [In, MarshalAs(UnmanagedType.LPStruct)] Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        void A00(); void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09();
        void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19();
        void A20(); void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29();
        void S30(); void S31(); void S32();
        [PreserveSig] int SetSampleTime(long time);
        void S34();
        [PreserveSig] int SetSampleDuration(long duration);
        void S36(); void S37(); void S38();
        [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out nint buffer, out uint maxLength, out uint currentLength);
        [PreserveSig] int Unlock();
        void B2();
        [PreserveSig] int SetCurrentLength(uint length);
    }

    [ComImport, Guid("bf94c121-5b05-4e6f-8000-ba598961414d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFTransform
    {
        void T00(); void T01(); void T02(); void T03();
        [PreserveSig] int GetOutputStreamInfo(uint stream, out MFT_OUTPUT_STREAM_INFO info);
        [PreserveSig] int GetAttributes(out IMFAttributes attributes);
        void T06(); void T07(); void T08(); void T09(); void T10();
        [PreserveSig] int GetOutputAvailableType(uint stream, uint index, out IMFMediaType type);
        [PreserveSig] int SetInputType(uint stream, IMFMediaType type, uint flags);
        [PreserveSig] int SetOutputType(uint stream, IMFMediaType type, uint flags);
        void T14(); void T15(); void T16(); void T17(); void T18(); void T19();
        [PreserveSig] int ProcessMessage(uint message, nint param);
        [PreserveSig] int ProcessInput(uint stream, IMFSample sample, uint flags);
        [PreserveSig] int ProcessOutput(uint flags, uint count, ref MFT_OUTPUT_DATA_BUFFER buffers, out uint status);
    }
}
