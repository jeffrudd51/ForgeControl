using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>What somebody new to ForgeControl meets first.</summary>
public class FirstUseTests
{
    [Fact]
    public void A_second_phone_with_the_same_name_gets_its_own()
    {
        Assert.Equal("Phone", HubServer.FreeName("Phone", []));
        Assert.Equal("Phone 2", HubServer.FreeName("Phone", ["phone", "Shop PC"]));
        Assert.Equal("Phone 3", HubServer.FreeName("Phone", ["Phone", "Phone 2"]));
    }

    [Fact]
    public void An_empty_Library_needs_no_backup_yet()
    {
        var dir = Directory.CreateTempSubdirectory("forge-empty").FullName;
        try
        {
            var s = new AppSettings { ProjectsFolder = dir, BackupEvery = "day" };
            Assert.Null(BackupRunner.Attention(s, DateTime.Now));
            var project = Directory.CreateDirectory(Path.Combine(dir, "001 Bracket")).FullName;
            File.WriteAllText(Path.Combine(project, "project.json"), "{}");
            Assert.Equal("No Library backup yet", BackupRunner.Attention(s, DateTime.Now));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("de-DE"), InlineData("sv-SE"), InlineData("fr-FR"), InlineData("th-TH"), InlineData("fi-FI"), InlineData("en-US")]
    public void Numbers_and_dates_are_written_for_the_printer_in_every_country(string name)
    {
        var c = Numbers.Plain(new System.Globalization.CultureInfo(name));
        Assert.Equal("-1234.5 0.0265", string.Create(c, $"{-1234.5} {0.0265:0.####}"));
        Assert.Equal("2026-12-24 14:30", new DateTime(2026, 12, 24, 14, 30, 0).ToString("yyyy-MM-dd HH:mm", c));
        Assert.Equal(new System.Globalization.CultureInfo(name).NumberFormat.CurrencySymbol, c.NumberFormat.CurrencySymbol);
    }

    [Fact]
    public async Task An_offline_printer_says_so_in_plain_words()
    {
        await using var m = new MoonrakerClient("127.0.0.1", 9);
        m.Start();
        for (var i = 0; i < 3; i++)
        {
            var e = await Assert.ThrowsAsync<MoonrakerException>(() => m.CallAsync("server.info"));
            Assert.Equal("Not connected", e.Message);
            await Task.Delay(700);
        }
    }
}

/// <summary>Uninstalling: what the ticks remove, and a Windows user name with an apostrophe.</summary>
public class UninstallTests
{
    [Fact]
    public void Removing_the_settings_keeps_your_work()
    {
        var dir = System.IO.Directory.CreateTempSubdirectory("fc-uninst-").FullName;
        try
        {
            foreach (var f in new[] { "settings.json", "settings.bak.json", "settings.json.tmp", "forgecontrol.log" })
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, f), "x");
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(dir, "slicer", "user"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "slicer", "user", "settings.json"), "x");
            ForgeControl.Services.Installer.RemoveSettingsFiles(dir);
            Assert.Equal(new[] { "forgecontrol.log" }, System.IO.Directory.GetFiles(dir).Select(System.IO.Path.GetFileName));
            Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dir, "slicer", "user", "settings.json")));
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("O'Brien")]
    [InlineData("O\u2019Brien")]
    public void The_program_folder_goes_even_with_an_apostrophe_in_the_user_name(string user)
    {
        var dir = System.IO.Path.Combine(System.IO.Directory.CreateTempSubdirectory("fc-apos-").FullName, user, "ForgeControl");
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "a.txt"), "x");
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -Command \"{ForgeControl.Services.Installer.RemoveFolderCommand(int.MaxValue, dir)}\"") { CreateNoWindow = true, UseShellExecute = false };
        using var p = System.Diagnostics.Process.Start(psi)!;
        Assert.True(p.WaitForExit(30_000));
        Assert.False(System.IO.Directory.Exists(dir));
        System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(dir))!, true);
    }
}
