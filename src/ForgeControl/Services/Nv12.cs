using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ForgeControl.Services;

/// <summary>
/// Turns a decoded camera picture (NV12, BT.601, full or video range) into Bgr32. Eight pixels at a time with the
/// processor's vector instructions, to the same values as one at a time: three cameras at 30 pictures a second each
/// took most of a processor core before.
/// </summary>
public static unsafe class Nv12
{
    /// <param name="half">Half width and height: each pixel is a 2×2 block's average, with that block's own colour.</param>
    public static void ToBgr(ReadOnlySpan<byte> luma, ReadOnlySpan<byte> chroma, int stride, int w, int h, bool half, bool fullRange,
                             Span<byte> bgra, bool vectors = true)
    {
        var scale = half ? 2 : 1;
        if (stride < w * scale || luma.Length < (long)stride * h * scale || chroma.Length < (long)stride * (half ? h : (h + 1) / 2)
            || bgra.Length < (long)w * h * 4) throw new ArgumentException("The picture is smaller than its size says.");
        // Fixed-point BT.601 (x256): video range stretches 16–235 to 0–255, full range uses the values as they are.
        var m = fullRange ? new Mix(0, 256, 359, 88, 183, 454) : new Mix(16, 298, 409, 100, 208, 516);
        fixed (byte* y = luma, uv = chroma, o = bgra)
            for (var row = 0; row < h; row++)
            {
                var y0 = y + (long)row * scale * stride;
                var c = uv + (long)(half ? row : row / 2) * stride;
                var dst = o + (long)row * w * 4;
                var x = vectors && Ssse3.IsSupported ? Row8(y0, half ? y0 + stride : null, c, dst, w, m) : 0;
                for (; x < w; x++)
                {
                    var x2 = half ? x * 2 : x;
                    var yy = half ? (y0[x2] + y0[x2 + 1] + y0[stride + x2] + y0[stride + x2 + 1] + 2) >> 2 : y0[x];
                    var l = m.YMul * (yy - m.YOff) + 128;
                    int d = c[x2 & ~1] - 128, e = c[x2 | 1] - 128;
                    var p = dst + x * 4;
                    p[0] = Clip((l + m.Bu * d) >> 8);
                    p[1] = Clip((l - m.Gu * d - m.Gv * e) >> 8);
                    p[2] = Clip((l + m.Rv * e) >> 8);
                    p[3] = 255;
                }
            }
    }

    readonly record struct Mix(short YOff, short YMul, short Rv, short Gu, short Gv, short Bu);

    static byte Clip(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);

    /// <summary>The row's pixels in eights (y1: the row under it when halving, else null). Returns how many were done.</summary>
    static int Row8(byte* y0, byte* y1, byte* uv, byte* dst, int w, Mix m)
    {
        static Vector128<short> Pair(int a, int b) => Vector128.Create((a & 0xFFFF) | (b << 16)).AsInt16();
        var ones = Vector128.Create((sbyte)1);
        var two = Vector128.Create((short)2);
        var yOff = Vector128.Create(m.YOff);
        var mid = Vector128.Create((short)128);
        var round = Vector128.Create(128);
        var low = Vector128.Create((short)0xFF);
        var alpha = Vector128.Create((byte)255);
        Vector128<short> mB = Pair(m.YMul, m.Bu), mR = Pair(m.YMul, m.Rv), mG = Pair(m.YMul, -m.Gu), mGv = Pair(-m.Gv, 0);
        var twice = Vector128.Create((byte)0, 1, 0, 1, 2, 3, 2, 3, 4, 5, 4, 5, 6, 7, 6, 7);   // one colour for two pixels
        var x = 0;
        for (; x + 8 <= w; x += 8)
        {
            Vector128<short> y, uvs;
            Vector128<short> d, e;
            if (y1 != null)
            {
                y = Sse2.Add(Ssse3.MultiplyAddAdjacent(Sse2.LoadVector128(y0 + x * 2), ones), Ssse3.MultiplyAddAdjacent(Sse2.LoadVector128(y1 + x * 2), ones));
                y = Sse2.ShiftRightLogical(Sse2.Add(y, two), 2);
                uvs = Sse2.LoadVector128(uv + x * 2).AsInt16();
                d = Sse2.And(uvs, low);
                e = Sse2.ShiftRightLogical(uvs, 8);
            }
            else
            {
                y = Sse2.UnpackLow(Sse2.LoadScalarVector128((long*)(y0 + x)).AsByte(), Vector128<byte>.Zero).AsInt16();
                uvs = Sse2.LoadScalarVector128((long*)(uv + x)).AsInt16();
                d = Ssse3.Shuffle(Sse2.And(uvs, low).AsByte(), twice).AsInt16();
                e = Ssse3.Shuffle(Sse2.ShiftRightLogical(uvs, 8).AsByte(), twice).AsInt16();
            }
            y = Sse2.Subtract(y, yOff);
            d = Sse2.Subtract(d, mid);
            e = Sse2.Subtract(e, mid);
            Vector128<short> ydL = Sse2.UnpackLow(y, d), ydH = Sse2.UnpackHigh(y, d), yeL = Sse2.UnpackLow(y, e), yeH = Sse2.UnpackHigh(y, e);
            Vector128<short> eL = Sse2.UnpackLow(e, Vector128<short>.Zero), eH = Sse2.UnpackHigh(e, Vector128<short>.Zero);
            Vector128<int> Done(Vector128<int> v) => Sse2.ShiftRightArithmetic(Sse2.Add(v, round), 8);
            var b = Sse2.PackSignedSaturate(Done(Sse2.MultiplyAddAdjacent(ydL, mB)), Done(Sse2.MultiplyAddAdjacent(ydH, mB)));
            var r = Sse2.PackSignedSaturate(Done(Sse2.MultiplyAddAdjacent(yeL, mR)), Done(Sse2.MultiplyAddAdjacent(yeH, mR)));
            var g = Sse2.PackSignedSaturate(Done(Sse2.Add(Sse2.MultiplyAddAdjacent(ydL, mG), Sse2.MultiplyAddAdjacent(eL, mGv))),
                                            Done(Sse2.Add(Sse2.MultiplyAddAdjacent(ydH, mG), Sse2.MultiplyAddAdjacent(eH, mGv))));
            var bg = Sse2.UnpackLow(Sse2.PackUnsignedSaturate(b, b), Sse2.PackUnsignedSaturate(g, g));
            var ra = Sse2.UnpackLow(Sse2.PackUnsignedSaturate(r, r), alpha);
            Sse2.Store(dst + x * 4, Sse2.UnpackLow(bg.AsInt16(), ra.AsInt16()).AsByte());
            Sse2.Store(dst + x * 4 + 16, Sse2.UnpackHigh(bg.AsInt16(), ra.AsInt16()).AsByte());
        }
        return x;
    }
}
