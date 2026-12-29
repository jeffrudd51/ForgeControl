using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A printed calibration test waits for its result: after a restart, and on another paired PC.</summary>
public class WaitingTestsTests
{
    static void InProfile(string name, Action run)
    {
        var was = Environment.GetEnvironmentVariable("FORGECONTROL_PROFILE");
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", name);
        try
        {
            Assert.EndsWith(name, AppSettings.LocalFolder);
            if (Directory.Exists(AppSettings.LocalFolder)) Directory.Delete(AppSettings.LocalFolder, true);
            run();
            if (Directory.Exists(AppSettings.LocalFolder)) Directory.Delete(AppSettings.LocalFolder, true);
        }
        finally { Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", was); }
    }

    static CalibrationJob Test(string id, double hoursAgo, bool printed = true, string printer = "Forge One", int head = 2, string preset = "PETG") => new()
    {
        Id = id, Kind = CalibrationKind.Temperature, SlicerMode = "temp", TestStart = 250, TestEnd = 225, TestStep = 5, Printer = printer, Head = head,
        Filament = preset, Gcode = $@"C:\not here\{id}.gcode", Made = DateTime.Now.AddHours(-hoursAgo), Printed = printed ? DateTime.Now.AddHours(-hoursAgo) : null,
    };

    static List<CalibrationJob> Sent(List<CalibrationJob> jobs)   // as it goes over the network
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        return JsonSerializer.Deserialize<List<CalibrationJob>>(JsonSerializer.Serialize(jobs, web), web)!;
    }

    [Fact]
    public void A_test_printed_on_one_pc_gets_its_result_on_another() => PrinterCardUiTests.UiHost.Run(() =>
    {
        List<CalibrationJob> laptop = [], server = [];
        InProfile("tests-laptop", () => { Calibration.Save(Test("a", 12)); Calibration.Save(Test("b", 1, printed: false)); laptop = Sent(Calibration.Shared()); });
        Assert.Equal("a", Assert.Single(laptop).Id);   // one that hasn't printed stays where its file is
        InProfile("tests-server", () =>
        {
            Assert.True(Calibration.Merge(laptop));
            Assert.False(Calibration.Merge(laptop));
            var job = WaitingTests.Waiting(Calibration.Jobs())!;
            Assert.Equal((250.0, 225.0, "temp", "Forge One"), (job.TestStart, job.TestEnd, job.SlicerMode, job.Printer));
            job.Saved = DateTime.Now;
            job.SavedAs = "PETG";
            Calibration.Save(job);
            server = Sent(Calibration.Shared());
            Assert.False(Calibration.Merge(laptop));   // the laptop's older copy doesn't undo the result
            Assert.Null(WaitingTests.Waiting(Calibration.Jobs()));
        });
        InProfile("tests-laptop", () =>
        {
            Calibration.Save(laptop[0]);
            Assert.True(Calibration.Merge(server));
            Assert.Null(WaitingTests.Waiting(Calibration.Jobs()));
        });
    });

    [Fact]
    public void A_test_set_aside_on_one_pc_goes_on_the_other_too() => PrinterCardUiTests.UiHost.Run(() => InProfile("tests-aside", () =>
    {
        Calibration.Save(Test("a", 2));
        Calibration.Save(Test("b", 1, printed: false));
        var copy = Sent(Calibration.Shared());
        foreach (var j in Calibration.Jobs()) Calibration.Forget(j);
        Assert.Empty(Calibration.Jobs());
        Assert.True(Assert.Single(Calibration.Shared()).Gone);
        Assert.False(Calibration.Merge(copy));
        Assert.Empty(Calibration.Jobs());
    }));

    [Fact]
    public void The_newest_printed_test_without_a_result_is_the_one_waiting()
    {
        var saved = Test("saved", 0.5);
        saved.Saved = DateTime.Now;
        CalibrationJob[] jobs = [Test("old", 24 * 8), Test("t2", 5), Test("t0", 3, head: 0), Test("unprinted", 1, printed: false), saved];
        Assert.Equal("t0", WaitingTests.Waiting(jobs)?.Id);
        Assert.Equal("t2", WaitingTests.Waiting(jobs, "Forge One", 2)?.Id);
        Assert.Null(WaitingTests.Waiting(jobs, "Forge Two"));
        Assert.Null(WaitingTests.Waiting(jobs, "Forge One", 2, "PLA"));
    }

    [Fact]
    public void The_pane_opens_on_the_test_that_waits_and_offers_its_choices() => PrinterCardUiTests.UiHost.Run(() => InProfile("tests-pane", () =>
    {
        var one = new PrinterViewModel(new PrinterConfig { Name = "Forge One", Host = "10.0.0.51" });
        var two = new PrinterViewModel(new PrinterConfig { Name = "Forge Two", Host = "10.0.0.52" });
        var printers = ((App)Application.Current).Printers;
        printers.Insert(0, one);
        printers.Insert(1, two);
        try
        {
            var preset = ProjectConverter.Filaments().FirstOrDefault() ?? "PETG";
            Calibration.Save(Test("tower", 11, printer: "Forge Two", head: 3, preset: preset));   // its file is on the PC that made it
            var pane = new CalibrationWizardPane();   // as after a restart
            T Get<T>(string name) where T : class => Assert.IsType<T>(pane.FindName(name));
            Assert.Equal("Forge One", (Get<ComboBox>("PrinterBox").SelectedItem as ComboBoxItem)?.Content);

            pane.Prepare();
            Assert.Equal("Forge Two", (Get<ComboBox>("PrinterBox").SelectedItem as ComboBoxItem)?.Content);
            Assert.Equal(3, Get<ComboBox>("HeadBox").SelectedIndex);
            Assert.Equal("Temperature", Get<TextBlock>("StepTitle").Text);
            Assert.Equal(Visibility.Visible, Get<StackPanel>("ChoiceList").Visibility);
            Assert.Equal(6, Get<StackPanel>("ChoiceList").Children.Count);   // 250 to 225 °C
            Assert.Equal("Save to the preset", Get<Button>("MainButton").Content);

            // Looking elsewhere is fine: opening the pane again doesn't drag you back to it, picking its toolhead does.
            Get<ComboBox>("PrinterBox").SelectedIndex = 0;
            pane.Prepare();
            Assert.Equal(0, Get<ComboBox>("PrinterBox").SelectedIndex);

            // The result was entered on another PC meanwhile: nothing left to pick.
            var done = Calibration.Jobs().Single();
            done.Saved = DateTime.Now;
            Calibration.Save(done);
            Assert.Null(WaitingTests.Waiting(Calibration.Jobs()));
        }
        finally { printers.Remove(one); printers.Remove(two); }
    }));
}
