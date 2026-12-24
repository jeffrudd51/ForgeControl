using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class PackageEscapeTests
{
    const string Exe = @"C:\Users\Someone\AppData\Local\Programs\ForgeControl\ForgeControl.exe";

    [Fact]
    public void The_task_runs_the_same_program_and_arguments_marked_as_relaunched()
    {
        Assert.Equal($"\"{Exe}\" --tray --relaunched", PackageEscape.CommandLine(Exe, new[] { "--tray" }, null));
        Assert.Equal($"\"{Exe}\" --relaunched", PackageEscape.CommandLine(Exe, Array.Empty<string>(), null));
    }

    [Fact]
    public void Relaunched_is_never_added_twice_and_spaces_are_quoted()
    {
        Assert.Equal($"\"{Exe}\" \"C:\\My Files\\a.3mf\" --relaunched",
                     PackageEscape.CommandLine(Exe, new[] { @"C:\My Files\a.3mf", "--relaunched" }, null));
    }

    [Fact]
    public void A_test_copy_keeps_its_profile()
    {
        Assert.Equal($"cmd.exe /c set FORGECONTROL_PROFILE=probe&& \"{Exe}\" --relaunched", PackageEscape.CommandLine(Exe, Array.Empty<string>(), "probe"));
    }
}
