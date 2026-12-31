using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Views;
using Xunit;
using Xunit.Sdk;

namespace ForgeControl.Tests;

/// <summary>
/// The settings on the left of every make's window: no text runs out of them at the smallest and the usual size, and
/// they get wider with the window. FORGECONTROL_UI_SHOTS (a folder) also saves pictures, drawn off screen.
/// </summary>
public class GeneratorWindowLayoutTests
{
    static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    static void Lay(FrameworkElement e, double w, double h)
    {
        for (var i = 0; i < 2; i++) { e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout(); }
    }

    [Fact]
    public void The_note_never_covers_the_picture()
    {
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                double[][] solid = [[1, 1, 1], [0.05, 0.28, 0.72], [0.78, 0.14, 0.25], [0.98, 0.90, 0.20]];
                var seen = Services.BlendCard.Cells.Select(k => Enumerable.Range(0, 3).Select(c => Math.Pow(solid[k.A][c], k.Thirds / 3.0) * Math.Pow(solid[k.B][c], 1 - k.Thirds / 3.0)).ToArray()).ToList();
                var pairs = Services.BlendCard.Cells.Where(k => k.A != k.B).Select(k => (k.A, k.B)).Distinct().Select(k => new Services.BlendCard.Pair(k.A, k.B, [0, 0, 0], [0, 0, 0])).ToArray();
                var card = Services.BlendCard.Picture(new(solid, pairs, 0.01, seen));
                var window = new GeneratorWindow(GeneratorKind.ColorCard);
                var content = (FrameworkElement)window.Content;
                window.Content = null;
                content.Resources.MergedDictionaries.Add(window.Resources);
                ((ForgeControl.Views.Makers.IMakerHost)window).ShowPng(card, string.Join(" ", Enumerable.Repeat("Saved. The slicer shows mixed colors as these filaments print them.", 4)));
                var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = content };
                foreach (var (w, h) in new[] { (884.0, 900.0), (1100, 520) })
                {
                    Lay(host, w, h);
                    var image = (FrameworkElement)window.FindName("PreviewImage");
                    var note = (FrameworkElement)window.FindName("PreviewNote");
                    Assert.True(image.ActualHeight > 50);
                    Assert.True(note.ActualHeight > 0);
                    Assert.True(note.TranslatePoint(new Point(0, 0), host).Y >= image.TranslatePoint(new Point(0, image.ActualHeight), host).Y);
                    if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } folder) continue;
                    var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(host);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var s = File.Create(Path.Combine(folder, $"note-{w:0}.png"));
                    enc.Save(s);
                }
                window.Close();
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new XunitException(failed.ToString());
    }

    [Fact]
    public void No_makes_settings_are_cut_off_and_they_grow_with_the_window()
    {
        var wrong = new List<string>();
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                foreach (var kind in Enum.GetValues<GeneratorKind>())
                {
                    var window = new GeneratorWindow(kind);
                    var content = (FrameworkElement)window.Content;
                    window.Content = null;
                    content.Resources.MergedDictionaries.Add(window.Resources);
                    var fields = Assert.IsType<Grid>(window.FindName("Fields"));
                    var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = content };
                    var widths = new List<double>();
                    foreach (var (w, h) in new[] { (684.0, 900.0), (884, 900), (1500, 900) })
                    {
                        Lay(host, w, h);
                        widths.Add(fields.ActualWidth);
                        foreach (var t in All<TextBlock>(fields).Where(t => t.IsVisible || t.Visibility == Visibility.Visible))
                        {
                            if (t.Text.Length == 0 || t.ActualWidth == 0 || t.TextTrimming != TextTrimming.None) continue;
                            var right = t.TransformToAncestor(fields).Transform(new Point(t.ActualWidth, 0)).X;
                            if (right > fields.ActualWidth + 0.5) wrong.Add($"{kind} at {w}: \"{t.Text}\" ends at {right:0} of {fields.ActualWidth:0}");
                        }
                        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is { Length: > 0 }
                            && (kind is GeneratorKind.ColorLithophane or GeneratorKind.Lithophane or GeneratorKind.Map or GeneratorKind.Logo or
                                GeneratorKind.NameSign or GeneratorKind.ToolTray or GeneratorKind.CookieCutter or GeneratorKind.Drawer or GeneratorKind.Box or GeneratorKind.Hook or
                                GeneratorKind.PhoneStand or GeneratorKind.ColorCard or GeneratorKind.ToolheadAlign or GeneratorKind.ShelfLegs or GeneratorKind.PhotoWall or GeneratorKind.Clicker or GeneratorKind.Ornament or GeneratorKind.Bearing or GeneratorKind.Fasteners or GeneratorKind.Keyring or GeneratorKind.NamePlate or GeneratorKind.Jar or GeneratorKind.QrSign))
                        {
                            var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                            bmp.Render(host);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(bmp));
                            using var s = File.Create(Path.Combine(Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS")!, $"{kind}-{w:0}.png"));
                            enc.Save(s);
                        }
                    }
                    var process = All<TextBlock>(fields).Single(t => t.Text == "Process").Visibility == Visibility.Visible;
                    if (process == kind is GeneratorKind.ColorCard or GeneratorKind.PhotoWall or GeneratorKind.ToolheadAlign) wrong.Add($"{kind}: process row shown: {process}");
                    if (widths[2] < widths[1] + 100) wrong.Add($"{kind}: the settings stay {widths[1]:0} wide in a wide window");
                    window.Close();
                }
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new XunitException("The windows didn't lay out: " + failed);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
