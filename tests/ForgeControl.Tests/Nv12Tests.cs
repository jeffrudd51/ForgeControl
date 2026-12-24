using System.Diagnostics;
using ForgeControl.Services;
using Xunit;
using Xunit.Abstractions;

namespace ForgeControl.Tests;

/// <summary>The camera pictures' colours: the fast way gives exactly the same pixels as one at a time.</summary>
public class Nv12Tests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Eight_at_a_time_equals_one_at_a_time(bool half, bool full)
    {
        const int stride = 160, rows = 96;
        var rnd = new Random(7);
        byte[] y = new byte[stride * rows], uv = new byte[stride * rows / 2];
        rnd.NextBytes(y); rnd.NextBytes(uv);
        for (var i = 0; i < 40; i++) { y[i] = (byte)(i % 2 * 255); uv[i] = (byte)(i / 2 % 2 * 255); }   // the extremes too
        foreach (var width in new[] { 150, 144, 6 })
        {
            int w = half ? width / 2 : width, h = half ? rows / 2 : rows;
            byte[] fast = new byte[w * h * 4], plain = new byte[w * h * 4];
            Nv12.ToBgr(y, uv, stride, w, h, half, full, fast);
            Nv12.ToBgr(y, uv, stride, w, h, half, full, plain, vectors: false);
            Assert.Equal(plain, fast);
        }
    }

    [Fact]
    public void Known_colours_come_out_right()
    {
        byte[] y = [255, 255, 0, 0, 255, 255, 0, 0], uv = [128, 128, 128, 128], o = new byte[2 * 4];
        Nv12.ToBgr(y, uv, 4, 2, 1, half: true, fullRange: true, o);
        Assert.Equal(new byte[] { 255, 255, 255, 255, 0, 0, 0, 255 }, o);
        Assert.Throws<ArgumentException>(() => Nv12.ToBgr(y, uv, 4, 4, 1, true, true, new byte[16]));
    }

    [Fact]
    public void Speed()
    {
        byte[] y = new byte[1920 * 1080], uv = new byte[1920 * 540], o = new byte[960 * 540 * 4];
        new Random(1).NextBytes(y); new Random(2).NextBytes(uv);
        double Ms(bool fast)
        {
            Nv12.ToBgr(y, uv, 1920, 960, 540, true, true, o, fast);
            var best = double.MaxValue;
            for (var i = 0; i < 40; i++) { var t = Stopwatch.GetTimestamp(); Nv12.ToBgr(y, uv, 1920, 960, 540, true, true, o, fast); best = Math.Min(best, Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
            return best;
        }
        output.WriteLine($"fast {Ms(true):0.00} ms, one at a time {Ms(false):0.00} ms");
    }
}
