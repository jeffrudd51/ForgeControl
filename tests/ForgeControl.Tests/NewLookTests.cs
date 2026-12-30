using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The app's own look: the palette, the drawn controls' sums, the timeline's guess and the settings behind them.</summary>
public class NewLookTests
{
    static double Light(Color c)
    {
        static double L(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }
    static double Contrast(Color a, Color b) { var (x, y) = (Light(a), Light(b)); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    [Fact]
    public void The_saved_look_wins_and_system_follows_windows()
    {
        Assert.True(Look.WantsDark("dark", false));
        Assert.False(Look.WantsDark("light", true));
        Assert.True(Look.WantsDark("system", true));
        Assert.False(Look.WantsDark("system", false));
        Assert.True(Look.WantsDark(null, true));
        Assert.Equal("system", new AppSettings().Look);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Words_can_be_read_on_every_ground(bool dark)
    {
        var p = dark ? Look.DarkColors : Look.LightColors;
        foreach (var ground in new[] { p.Ground, p.Top, p.Card, p.Raised })
        {
            Assert.True(Contrast(p.Text, ground) >= 7, $"text on {ground}");
            Assert.True(Contrast(p.Dim, ground) >= 4.5, $"dim on {ground}: {Contrast(p.Dim, ground):0.0}");
            foreach (var c in new[] { p.Faint, p.Warn, p.Bad, p.Good }) Assert.True(Contrast(c, ground) >= 3.9, $"{c} on {ground}: {Contrast(c, ground):0.0}");
        }
        Assert.True(Contrast(p.OnText, p.Text) >= 7);
    }

    [Fact]
    public void Warnings_can_all_be_turned_off_and_start_as_a_number_on_alerts()
    {
        var w = new WarningSettings();
        Assert.False(w.Bar);
        Assert.True(w.Offline && w.ToSave && w.LowSpool && w.Care && w.Backup && w.Disk);
        w.AllOff();
        Assert.False(w.Offline || w.ToSave || w.LowSpool || w.Care || w.Backup || w.Disk);
    }

    [Fact]
    public void Alerts_and_their_cards_can_be_turned_off_and_start_on()
    {
        Assert.True(new WarningSettings().Show);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<WarningSettings>("{\"Bar\":true}")!.Show);   // settings saved before there was a choice
        var n = new NotificationSettings { FirstLayer = true, CheckFirstLayer = true };
        n.AllOff();
        foreach (var kind in new[] { AlertKind.Finished, AlertKind.PlateDone, AlertKind.Failed, AlertKind.Cancelled, AlertKind.Paused, AlertKind.Problem, AlertKind.Offline, AlertKind.FirstLayer, AlertKind.FirstLayerProblem })
            Assert.False(Notifier.IsOn(n, kind), $"{kind}");
    }

    [Fact]
    public void A_spool_half_left_looks_half_full()
    {
        Assert.Equal(10, Spool.Wound(1, 4, 10), 3);
        Assert.Equal(7, Spool.Wound(0.5, 4, 10), 3);
        Assert.True(Spool.Wound(0, 4, 10) > 4);   // never quite gone
        Assert.Equal(10, Spool.Wound(3, 4, 10), 3);
    }

    /// <summary>A fuller spool shows more of its color, an empty slot none. FORGECONTROL_SPOOL_SHOTS also saves a sheet, dark and light.</summary>
    [Fact]
    public void A_fuller_spool_shows_more_of_its_color() => PrinterCardUiTests.UiHost.Run(() =>
    {
        static RenderTargetBitmap Draw(FrameworkElement e, int w, int h)
        {
            e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout();
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(e);
            return bmp;
        }
        static int Red(double left, bool empty = false)
        {
            var bmp = Draw(new Spool { Width = 100, Height = 100, Color = Brushes.Red, Left = left, IsEmpty = empty }, 100, 100);
            var px = new byte[100 * 100 * 4];
            bmp.CopyPixels(px, 400, 0);
            return Enumerable.Range(0, 10000).Count(i => px[i * 4 + 2] > 90 && px[i * 4 + 1] < px[i * 4 + 2] * 0.6);
        }
        int none = Red(1, true), little = Red(0.05), half = Red(0.5), full = Red(1);
        Assert.Equal(0, none);
        Assert.True(little > 300 && half > little * 1.4 && full > half * 1.4, $"{little} {half} {full}");

        if (Environment.GetEnvironmentVariable("FORGECONTROL_SPOOL_SHOTS") is not { Length: > 0 } dir) return;
        var before = Look.IsDark ? "dark" : "light";
        foreach (var look in new[] { "dark", "light" })
        {
            Look.Apply(look);
            var rows = new StackPanel();
            var levels = new[] { 1, 0.9, 0.7, 0.45, 0.15, 0.03 };
            var labels = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var l in levels) labels.Children.Add(new TextBlock { Text = $"{l:P0}", Width = 136, Margin = new Thickness(8, 8, 8, 0), TextAlignment = TextAlignment.Center, FontSize = 18, Foreground = Brushes.Gray });
            rows.Children.Add(labels);
            foreach (var color in new[] { "#111111", "#FF6A1A", "#F4F4F2" })
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var l in levels)
                    row.Children.Add(new Spool { Width = 136, Height = 136, Margin = new Thickness(8), Left = l, Color = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) });
                rows.Children.Add(row);
            }
            foreach (var size in new[] { 92, 54, 38, 22 })
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var (color, left, hot) in new[] { ("#FF6A1A", 1.0, true), ("#111111", 0.5, false), ("#F4F4F2", 0.45, false), ("#111111", 0.9, false), ("#2E8B57", 0.15, false), ("", 0.0, false) })
                    row.Children.Add(new Spool { Width = size, Height = size, Margin = new Thickness(8), Hot = hot, Left = left, IsEmpty = color.Length == 0,
                        Color = color.Length == 0 ? null : new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) });
                rows.Children.Add(row);
            }
            var page = new Border { Child = rows };
            page.SetResourceReference(Border.BackgroundProperty, "ApplicationBackgroundBrush");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(Draw(page, 930, 790)));
            using var s = System.IO.File.Create(System.IO.Path.Combine(dir, $"spools-{look}.png"));
            enc.Save(s);
        }
        Look.Apply(before);
    });

    [Fact]
    public void Tiles_fill_the_row()
    {
        Assert.Equal((3, 100.0), TilePanel.Fit(320, 90, 10));
        Assert.Equal((1, 80.0), TilePanel.Fit(80, 90, 10));
        Assert.Equal((1, 90.0), TilePanel.Fit(double.PositiveInfinity, 90, 10));
    }

    [Fact]
    public void The_small_picture_snaps_to_the_nearest_corner()
    {
        Assert.Equal(0, SmallCamera.Nearest(new Point(10, 10), 400, 200));
        Assert.Equal(1, SmallCamera.Nearest(new Point(390, 10), 400, 200));
        Assert.Equal(2, SmallCamera.Nearest(new Point(10, 190), 400, 200));
        Assert.Equal(3, SmallCamera.Nearest(new Point(390, 190), 400, 200));
    }

    [Fact]
    public void The_small_picture_is_off_until_asked_for()
    {
        Assert.False(new PrinterConfig().SmallPicture);
        Assert.Equal(2, new PrinterConfig().SmallCorner);
    }

    [Fact]
    public void The_models_picture_fills_between_its_own_top_and_bottom()
    {
        var px = new byte[10 * 10 * 4];
        for (var y = 3; y < 8; y++) for (var x = 2; x < 8; x++) px[(y * 10 + x) * 4 + 3] = 255;
        var (top, bottom) = BuildPicture.Span(BitmapSource.Create(10, 10, 96, 96, PixelFormats.Bgra32, null, px, 40));
        Assert.Equal(0.3, top, 3);
        Assert.Equal(0.8, bottom, 3);
        Assert.Equal((0.0, 1.0), BuildPicture.Span(null));
    }

    [Theory]
    [InlineData("#F27427", "Orange"), InlineData("#FFFFFF", "White"), InlineData("#000000", "Black"), InlineData("#808080", "Gray")]
    [InlineData("#C2277C", "Pink"), InlineData("#22A03C", "Green"), InlineData("#1E3A8A", "Blue"), InlineData("#8D6E63", "Brown")]
    public void Colors_have_plain_names(string hex, string name) => Assert.Equal(name, ColorNames.Of((Color)ColorConverter.ConvertFromString(hex)));

    [Fact]
    public void The_next_plates_line_comes_apart_for_the_card()
    {
        Assert.Equal(("Next: Wrapping Paper Clip", "6 min, then 3 more waiting"), PrinterViewModel.NextParts("Next: Wrapping Paper Clip (6 min) · 3 more waiting. Clear the bed first."));
        Assert.Equal(("Something else", ""), PrinterViewModel.NextParts("Something else"));
    }

    static readonly DateTime Noon = new(2026, 12, 28, 12, 0, 0);
    static QueueItem Item(string name, string? on, int order, int hours, params string[] pool) =>
        new(name, name, 1, 1, "Plate 1", false, "queued", on, null, pool.ToList(), "", hours * 3600, 10, new(), "", order, null);

    [Fact]
    public void The_timeline_puts_plates_one_after_the_other()
    {
        var plan = QueuePlan.Build(Noon, new[] { new PlanPrinter("A", true, Noon.AddHours(-1), Noon.AddHours(1)), new PlanPrinter("B", true) },
            new[] { Item("one", "A", 1, 2), Item("two", "A", 2, 1), Item("pool", null, 3, 1, "A", "B") });
        Assert.True(plan[0].Printing);
        Assert.Equal(Noon.AddHours(1), plan.Single(b => b.Item?.Project == "one").From);
        Assert.Equal(Noon.AddHours(3), plan.Single(b => b.Item?.Project == "two").From);
        // The pool's plate goes to the printer that is free first.
        Assert.Equal("B", plan.Single(b => b.Item?.Project == "pool").Printer);
    }

    [Fact]
    public void A_plate_that_comes_up_at_night_waits_for_the_morning()
    {
        var night = Noon.Date.AddHours(23.5);
        var b = QueuePlan.Build(Noon, new[] { new PlanPrinter("A", true, Noon, night) }, new[] { Item("one", "A", 1, 2) }).Last();
        Assert.Equal(Noon.Date.AddDays(1).AddHours(7), b.From);
        Assert.Equal(night, b.BedWaits);
        Assert.Equal(Noon.Date.AddHours(7), QueuePlan.Awake(Noon.Date.AddHours(3)));
        Assert.Equal(Noon, QueuePlan.Awake(Noon));
    }

    [Fact]
    public void The_phone_and_wall_pages_have_both_looks_and_write_nothing_on_the_camera()
    {
        foreach (var page in new[] { PhonePage.Html, WallPage.Html }) Assert.Contains("prefers-color-scheme: dark", page);
        Assert.DoesNotContain(".cam .tag", PhonePage.Html);
        Assert.DoesNotContain("💡", PhonePage.Html);
    }

    [Fact]
    public void An_empty_queue_is_a_clear_page_and_an_unread_one_does_not_claim_to_be_empty()
    {
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                var q = new QueueView();
                UIElement Part(string name) => (UIElement)q.FindName(name);
                Assert.True(q.ShowEmpty(true));
                Assert.Equal(Visibility.Collapsed, Part("EmptyPanel").Visibility);   // not read yet
                q._read = true;
                Assert.True(q.ShowEmpty(true));
                Assert.Equal(Visibility.Visible, Part("EmptyPanel").Visibility);
                foreach (var name in new[] { "ListScroller", "LineScroller", "ModeButton" }) Assert.Equal(Visibility.Collapsed, Part(name).Visibility);
                Assert.Equal("", ((TextBlock)Part("SummaryText")).Text);
                Part("ErrorText").Visibility = Visibility.Visible;                    // the server couldn't be reached
                Assert.True(q.ShowEmpty(true));
                Assert.Equal(Visibility.Collapsed, Part("EmptyPanel").Visibility);
                Assert.False(q.ShowEmpty(false));
                Assert.Equal(Visibility.Visible, Part("ModeButton").Visibility);
            }
            catch (Exception e) { failed = e; }
        });
        Assert.Null(failed);
    }

    [Fact]
    public void Import_in_the_Library_offers_files_and_a_folder()
    {
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                var menu = ((Button)new GalleryView().FindName("ImportButton")).ContextMenu;
                Assert.Equal(new[] { "Files…", "A folder…" }, menu.Items.OfType<MenuItem>().Select(i => i.Header));
            }
            catch (Exception e) { failed = e; }
        });
        Assert.Null(failed);
    }
}
