using System.IO;
using System.Text.Json;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class StagingTests
{
    static StagedJob Stage(string printer, out string folder)
    {
        folder = Path.Combine(Staging.Root, "Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "job.json"), JsonSerializer.Serialize(new JobInfo
        {
            Printer = printer, File = "Test.gcode", Status = "finished", Started = DateTime.Now.AddHours(-1), Ended = DateTime.Now,
        }));
        File.WriteAllText(Path.Combine(folder, "Test.gcode"), "G28");
        return StagedJob.Load(folder)!;
    }

    [Fact]
    public void A_calibration_test_is_never_offered_for_the_library()
    {
        Assert.True(Staging.IsTest("ForgeControl/Calibration_Temperature_PETG_T3.gcode"));
        Assert.False(Staging.IsTest("ForgeControl/Benchy.gcode"));
        Assert.False(Staging.IsTest("Calibration_cube.gcode"));   // a file of yours
        var job = Stage("Mr. Orange", out var folder);
        try
        {
            job.Info.File = "ForgeControl/Calibration_Flow_PETG_T3.gcode";
            job.Save();
            Assert.DoesNotContain(Staging.Pending("Mr. Orange"), j => j.Folder == folder);
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    [Fact]
    public void A_discarded_print_stops_waiting_even_when_its_gcode_is_still_open()
    {
        var job = Stage("Mr. Orange", out var folder);
        try
        {
            Assert.Contains(Staging.Pending("Mr. Orange"), j => j.Folder == folder);

            // A file still open, as a copy of the gcode or a virus check would have it: the folder can't be removed.
            using (new FileStream(Path.Combine(folder, "Test.gcode"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Staging.Discard(job);
                // Saved: nothing waits for Save / Don't save, so no banner can come back for it.
                Assert.DoesNotContain(Staging.Pending("Mr. Orange"), j => j.Folder == folder);
            }
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    [Fact]
    public void A_gcode_download_that_ends_after_the_discard_does_not_put_the_print_back()
    {
        var job = Stage("Mr. Orange", out var folder);
        var other = StagedJob.Load(folder)!;   // the same print held by something else, as a download does
        try
        {
            using (new FileStream(Path.Combine(folder, "Test.gcode"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Staging.Discard(job);
                // The download ends after the discard: GcodeComplete = true, then job.Save().
                other.Info.GcodeComplete = true;
                other.Save();
                Assert.False(File.Exists(Path.Combine(folder, "job.json")));
                Assert.DoesNotContain(Staging.Pending("Mr. Orange"), j => j.Folder == folder);
            }
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    [Fact]
    public void The_banner_says_how_many_more_prints_wait()
    {
        var job = Stage("Mr. Orange", out var folder);
        try
        {
            Assert.Contains("finished", ForgeControl.ViewModels.PrinterViewModel.PendingLine(job, 0));
            Assert.EndsWith("· 2 more waiting", ForgeControl.ViewModels.PrinterViewModel.PendingLine(job, 2));
            Assert.Equal("", ForgeControl.ViewModels.PrinterViewModel.PendingLine(null, 3));
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    [Fact]
    public void A_discarded_print_leaves_nothing_behind()
    {
        var job = Stage("Mr. Orange", out var folder);
        try
        {
            Staging.Discard(job);
            Assert.False(Directory.Exists(folder));
            Assert.DoesNotContain(Staging.Pending("Mr. Orange"), j => j.Folder == folder);
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }
}
