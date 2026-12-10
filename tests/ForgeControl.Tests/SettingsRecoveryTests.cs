using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A shutdown in the middle of a save must never reset the PC to the setup guide.</summary>
[Collection("settings files")]
public class SettingsRecoveryTests
{
    static string Tmp => AppSettings.FilePath + ".tmp";
    static string Bak => Path.Combine(AppSettings.Folder, "settings.bak.json");

    static void Clean()
    {
        Directory.CreateDirectory(AppSettings.Folder);
        foreach (var f in new[] { AppSettings.FilePath, Tmp, Bak }) File.Delete(f);
    }

    static string With(string printer) =>
        System.Text.Json.JsonSerializer.Serialize(new AppSettings { Printers = [new PrinterConfig { Name = printer, Host = "10.0.0.1" }] });

    [Fact]
    public void A_save_cut_off_by_a_shutdown_uses_the_new_file()
    {
        Clean();
        try
        {
            // The old file was moved aside, the new one never moved in.
            File.WriteAllText(Bak, With("Old"));
            File.WriteAllText(Tmp, With("New"));
            var s = AppSettings.Load();
            Assert.Equal("New", Assert.Single(s.Printers).Name);
            Assert.True(File.Exists(AppSettings.FilePath));   // put back in place
        }
        finally { Clean(); }
    }

    [Fact]
    public void A_half_written_new_file_falls_back_to_the_old_one()
    {
        Clean();
        try
        {
            File.WriteAllText(Bak, With("Old"));
            File.WriteAllText(Tmp, "{ \"Printers\": [ { \"Na");
            Assert.Equal("Old", Assert.Single(AppSettings.Load().Printers).Name);
        }
        finally { Clean(); }
    }

    [Fact]
    public void Nothing_at_all_is_a_first_run()
    {
        Clean();
        try { Assert.Empty(AppSettings.Load().Printers); }
        finally { Clean(); }
    }
}
