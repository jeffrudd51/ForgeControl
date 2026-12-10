using System.IO;
using ForgeControl.Services;
using Xunit;

public class SlicerPayloadLiveTests
{
    /// <summary>A real setup (FORGECONTROL_SETUP_EXE; skipped without it) unpacks a slicer that can run.</summary>
    [Fact]
    public void A_published_setup_unpacks_its_slicer()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SETUP_EXE") is not { Length: > 0 } exe) return;
        var dir = Path.Combine(Path.GetTempPath(), "payload-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.True(SlicerPayload.Install(exe, dir));
            Assert.True(File.Exists(Path.Combine(dir, "slicer", "orca-slicer.exe")));
            Assert.False(SlicerPayload.Install(exe, dir));   // the same one again: left alone

            // A newer setup while a file of the old slicer is held open: the new one waits for it rather than failing.
            File.WriteAllText(Path.Combine(dir, "slicer", ".forge-payload"), "older");
            var held = File.Open(Path.Combine(dir, "slicer", "orca-slicer.exe"), FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = Task.Run(async () => { await Task.Delay(2000); held.Dispose(); });
            Assert.True(SlicerPayload.Install(exe, dir));
            Assert.True(File.Exists(Path.Combine(dir, "slicer", "orca-slicer.exe")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
