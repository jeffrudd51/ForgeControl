using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The slicer's own log files are kept for a week and to a size, and an open one is left alone.</summary>
public class SlicerLogTests
{
    static string Make(string dir, string name, int bytes, DateTime written)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTime(path, written);
        return path;
    }

    [Fact]
    public void Old_logs_go_then_the_oldest_until_the_rest_fit()
    {
        var dir = Directory.CreateTempSubdirectory("slicerlogs").FullName;
        try
        {
            var now = new DateTime(2026, 12, 14, 12, 0, 0);
            var old = Make(dir, "debug_old.log.0", 100, now.AddDays(-9));
            var a = Make(dir, "debug_a.log.0", 400, now.AddDays(-3));
            var b = Make(dir, "debug_b.log.0", 400, now.AddDays(-2));
            var c = Make(dir, "debug_c.log.0", 400, now.AddHours(-1));

            var freed = Slicers.TrimLogs(dir, now, TimeSpan.FromDays(7), 900);

            Assert.Equal(500, freed);
            Assert.False(File.Exists(old));
            Assert.False(File.Exists(a));
            Assert.True(File.Exists(b));
            Assert.True(File.Exists(c));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_log_still_open_is_skipped_and_the_next_one_goes()
    {
        var dir = Directory.CreateTempSubdirectory("slicerlogs").FullName;
        try
        {
            var now = new DateTime(2026, 12, 14, 12, 0, 0);
            var open = Make(dir, "debug_open.log.0", 100, now.AddDays(-10));
            var old = Make(dir, "debug_old.log.0", 100, now.AddDays(-8));
            var recent = Make(dir, "debug_new.log.0", 100, now);
            using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Equal(100, Slicers.TrimLogs(dir, now, TimeSpan.FromDays(7), 1000));

            Assert.True(File.Exists(open));
            Assert.False(File.Exists(old));
            Assert.True(File.Exists(recent));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void No_log_folder_is_nothing_to_do() =>
        Assert.Equal(0, Slicers.TrimLogs(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), DateTime.Now, TimeSpan.FromDays(7), 1));
}
