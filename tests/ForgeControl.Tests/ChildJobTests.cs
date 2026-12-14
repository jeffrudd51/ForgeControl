using System.Diagnostics;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class ChildJobTests
{
    [Fact]
    public void A_program_in_the_job_ends_when_the_job_closes()
    {
        // ping waits about a minute: long enough to see that it is ended, not finished.
        var p = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        var job = ChildJob.NewJob();
        try
        {
            Assert.NotEqual(IntPtr.Zero, job);
            Assert.True(ChildJob.Assign(job, p));
            Assert.False(p.WaitForExit(500));
            ChildJob.Close(job);   // what happens when ForgeControl ends
            Assert.True(p.WaitForExit(5000), "the program kept running after the job closed");
        }
        finally
        {
            if (!p.HasExited) p.Kill();
            p.Dispose();
        }
    }
}
