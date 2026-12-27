using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The wall speed test: the tower, its speeds, and the range its result keeps outer walls out of.</summary>
public class WallSpeedTests
{
    static readonly List<SpeedBand> Bands = WallSpeed.Bands(WallSpeed.Speeds(0));

    [Fact]
    public void It_tries_only_speeds_the_filament_can_melt()
    {
        Assert.Equal((30, 150, 13), (Bands[0].Speed, Bands[^1].Speed, Bands.Count));
        var slow = WallSpeed.Speeds(9.5);
        Assert.Equal(110, slow[^1]);
        Assert.True(slow[^1] * ProcessWizard.LineArea(0.42, 0.2) <= 9.5 * 0.9);
        Assert.Contains("PLA", Assert.Throws<InvalidOperationException>(() => WallSpeed.Speeds(4)).Message);
    }

    [Theory]
    [InlineData(new[] { 60, 70 }, 50, 80)]
    [InlineData(new[] { 50, 100 }, 40, 110)]          // both, and what lies between
    [InlineData(new[] { 30, 40 }, 20, 50)]
    [InlineData(new[] { 140, 150 }, 130, WallSpeed.NoTop)]
    public void The_range_runs_between_clean_speeds(int[] bad, int min, int max)
    {
        var r = WallSpeed.Work(Bands, bad);
        Assert.Equal((true, min, max), (r.On, r.Min, r.Max));
        // Whatever a profile asks for, the wall never prints at a speed that showed lines.
        for (var asked = 20; asked <= 150; asked += 5)
            Assert.DoesNotContain(ProcessWizard.OutsideBand(asked, true, r.Min, r.Max), bad);
    }

    [Fact]
    public void No_lines_means_nothing_to_skip_and_lines_everywhere_is_no_result()
    {
        Assert.False(WallSpeed.Work(Bands, []).On);
        Assert.Contains("belt", Assert.Throws<InvalidOperationException>(() => WallSpeed.Work(Bands, Bands.Select(b => b.Speed).ToList())).Message);
    }

    [Fact]
    public void The_printer_profile_takes_the_range_and_gives_it_back()
    {
        var m = new JsonObject { ["name"] = "A", ["z_offset"] = "0.01", ["resonance_avoidance"] = "1", ["min_resonance_avoidance_speed"] = "40", ["max_resonance_avoidance_speed"] = "90" };
        Assert.Equal((40, 90), WallSpeed.BandOf(m));
        WallSpeed.Write(m, WallSpeed.Work(Bands, [60, 70]));
        Assert.Equal((50, 80), WallSpeed.BandOf(m));
        Assert.Equal("0.01", m["z_offset"]!.ToString());
        WallSpeed.Write(m, WallSpeed.Work(Bands, []));
        Assert.Null(WallSpeed.BandOf(m));
    }

    [Fact]
    public void A_blocky_test_fits_in_its_picture()
    {
        var png = ModelPreview.Render(new[] { (WallSpeed.Model(Bands.Select(b => b.Speed).ToList()), Colors.Orange, 0.0) }, 100);
        var bmp = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(png)), PixelFormats.Bgra32, null, 0);
        var px = new byte[100 * 100 * 4];
        bmp.CopyPixels(px, 400, 0);
        bool Drawn(int x, int y) => px[(y * 100 + x) * 4 + 3] > 8;
        Assert.True(Drawn(50, 50));
        for (var i = 0; i < 100; i++) Assert.False(Drawn(i, 0) || Drawn(i, 99) || Drawn(0, i) || Drawn(99, i));
    }

    [Fact]
    public void Only_the_outer_wall_gets_the_blocks_speed()
    {
        string[] g =
        [
            "G1 X0 Y0 Z0.2 F9000", ";TYPE:Outer wall", "G1 F1800", "G1 X10 Y0 E0.4",      // first layer: left alone
            "G1 Z5.2 F9000", ";TYPE:Inner wall", "G1 F6000", "G1 X0 Y0 E0.4",
            ";TYPE:Outer wall", "G1 F2400", "G1 X10 Y0 E0.4 ; wall", "G1 X10 Y10 E0.4", "G1 X20 Y10",
        ];
        var r = Calibration.OuterWallSpeed(g, z => WallSpeed.SpeedAt(Bands, z)).ToList();
        Assert.Equal("G1 X10 Y0 E0.4", r[3]);
        Assert.Equal("G1 X0 Y0 E0.4", r[7]);
        Assert.Equal("G1 X10 Y0 E0.4 F2400 ; wall", r[10]);   // the second block: 40 mm/s
        Assert.Equal("G1 X10 Y10 E0.4 F2400", r[11]);
        Assert.Equal("G1 X20 Y10 F2400", r[12]);                // the slicer's own speed is back for the travel
        Assert.Equal(g.Length, r.Count);
        Assert.Null(WallSpeed.SpeedAt(Bands, 0.2));
        Assert.Equal(30, WallSpeed.SpeedAt(Bands, 5.0));
        Assert.Equal(150, WallSpeed.SpeedAt(Bands, 65));
    }

    [Fact]
    public void New_print_profiles_keep_out_of_the_measured_range()
    {
        string Outer((int, int)? skip, double flow = 0) =>
            ProcessWizard.Changes(new(0.20, ProcessGoal.Balanced, ProcessStrength.Standard, false, BrimChoice.Auto, false, "x", flow, SkipSpeeds: skip), new JsonObject())
                         .First(c => c.Key == "outer_wall_speed").Value;
        Assert.Equal("100", Outer(null));
        Assert.Equal("120", Outer((70, 120)));
        Assert.Equal("70", Outer((70, 120), 9.5));             // 120 is more than this one melts
        Assert.Equal("80", Outer((80, WallSpeed.NoTop)));
    }

    [Fact]
    public void The_wizard_takes_several_blocks_or_none() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var pane = new CalibrationWizardPane();
        pane.Prepare(new CalibrationJob { Kind = CalibrationKind.WallSpeed, Printer = "Test", Filament = "Anycubic PLA", Machine = "Test", Printed = DateTime.Now, Speeds = Bands });
        T Named<T>(string n) where T : class => Assert.IsAssignableFrom<T>(pane.FindName(n));
        var ticks = Named<StackPanel>("ChoiceList").Children.OfType<CheckBox>().ToList();
        var save = Named<Button>("MainButton");
        string Note() => Named<TextBlock>("Note").Text.Replace('\u00a0', ' ');
        void Click(CheckBox t) { t.IsChecked = t.IsChecked != true; t.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        Assert.Equal(14, ticks.Count);
        Assert.StartsWith("Wall speed", Named<TextBlock>("StepTitle").Text);
        Assert.Equal(3, Named<StackPanel>("StepList").Children.Count);
        Assert.False(save.IsEnabled);
        Click(ticks.First(t => (int)t.Tag == 60));
        Click(ticks.First(t => (int)t.Tag == 70));
        Assert.True(save.IsEnabled);
        Assert.Contains("between 50 and 80 mm/s", Note());
        Shot(pane, Named<StackPanel>("Body"));
        Click(ticks[^1]);                                      // none: the others go
        Assert.Single(ticks, t => t.IsChecked == true);
        Assert.Contains("no speeds to skip", Note());
        foreach (var t in ticks.Where(t => (int)t.Tag > 0)) Click(t);
        Assert.False(save.IsEnabled);
        Assert.Contains("belt", Note());
    });

    static void Shot(CalibrationWizardPane pane, StackPanel body)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } shots) return;
        var parent = (ContentControl)body.Parent;
        parent.Content = null;
        body.Resources.MergedDictionaries.Add(pane.Resources);
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = body };
        System.Windows.Documents.TextElement.SetForeground(host, Brushes.White);
        for (var i = 0; i < 2; i++) { host.Measure(new Size(440, 1500)); host.Arrange(new Rect(0, 0, 440, 1500)); host.UpdateLayout(); }
        var bmp = new RenderTargetBitmap(440, 1500, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var s = File.Create(Path.Combine(shots, "wall-speed.png"));
        enc.Save(s);
    }

    /// <summary>
    /// Makes and slices the real tower (FORGECONTROL_WALL_OUT = a folder; FORGECONTROL_SLICER_EXE and _DATADIR: a copy), checks
    /// each block's outer wall speed in the gcode, and saves a result into the copied printer profile.
    /// </summary>
    [Fact]
    public async Task Live_the_tower_slices_and_saves()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_WALL_OUT") is not { Length: > 0 } outDir) return;
        Assert.DoesNotContain(@"AppData\Roaming\ForgeControl", SlicerProfiles.AppData);   // a copy, never the real profiles
        var machine = SlicerProfiles.MachineProfiles().First().Name;
        var filament = Environment.GetEnvironmentVariable("FORGECONTROL_WALL_FILAMENT") ?? "Anycubic PLA";
        var job = await Calibration.PrepareAsync(CalibrationKind.WallSpeed, "Test", machine, 1, 4, "spool", filament, null, null, null, default);
        File.Copy(job.Gcode, Path.Combine(outDir, "wall.gcode"), true);
        foreach (var f in new[] { "machine.json", "process.json", "filament.json", "wall_speed.stl" })
            File.Copy(Path.Combine(Path.GetDirectoryName(job.Gcode)!, f), Path.Combine(outDir, f), true);
        double x = 0, y = 0, z = 0, feed = 0;
        var type = "";
        var seen = new Dictionary<int, double>();   // speed → mm of outer wall
        foreach (var l in File.ReadLines(job.Gcode))
        {
            if (l.StartsWith(";TYPE:")) type = l[6..];
            if (!l.StartsWith("G1 ")) continue;
            double? V(char c) => Regex.Match(l.Split(';')[0], $@"\s{c}(-?[\d.]+)") is { Success: true } m ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            var (nx, ny) = (V('X') ?? x, V('Y') ?? y);
            z = V('Z') ?? z; feed = V('F') ?? feed;
            if (type == "Outer wall" && z > 0.3 && V('E') > 0 && (nx != x || ny != y))
            {
                Assert.Equal(WallSpeed.SpeedAt(job.Speeds, z)!.Value, feed / 60, 1);
                seen[(int)Math.Round(feed / 60)] = seen.GetValueOrDefault((int)Math.Round(feed / 60)) + Math.Sqrt((nx - x) * (nx - x) + (ny - y) * (ny - y));
            }
            (x, y) = (nx, ny);
        }
        Assert.Equal(job.Speeds.Select(b => b.Speed), seen.Keys.Order());
        Assert.All(seen.Values, mm => Assert.True(mm > 24 * 200));
        WallSpeed.Save(job, [60, 70]);
        Assert.Equal((50, 80), WallSpeed.BandOf(SlicerProfiles.Flatten("machine", machine)));
        File.WriteAllText(Path.Combine(outDir, "wall.txt"), $"{job.Minutes} min, {job.Grams} g, {machine}, " + string.Join(", ", seen.OrderBy(s => s.Key).Select(s => $"{s.Key}: {s.Value:0} mm")));
        Calibration.Forget(job);
    }
}
