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
/// The Tools tab and Make something are tiles: each tool, and each thing to make, is one button with no button inside
/// it. FORGECONTROL_UI_SHOTS (a folder) also saves a picture of each, drawn off screen, to look at.
/// </summary>
public class ToolsLayoutUiTests
{
    static List<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) found.Add(t);
            found.AddRange(All<T>(c));
        }
        return found;
    }

    static void Shot(FrameworkElement e, string name, double w, double h)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = e, Width = w, Height = h };
        host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var s = File.Create(Path.Combine(dir, name + ".png"));
        enc.Save(s);
    }

    [Fact]
    public void Every_tool_and_every_make_is_one_tile_button()
    {
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                var tools = new ToolsView { Width = 1300, Height = 700 };
                tools.Measure(new Size(1300, 700)); tools.Arrange(new Rect(0, 0, 1300, 700)); tools.UpdateLayout();
                var tiles = All<Button>(tools).Where(b => b.Style == tools.FindResource("Tile")).ToList();
                Assert.True(tiles.Count >= 5, $"{tiles.Count} tool tiles");
                Assert.All(tiles, t => Assert.Empty(All<Button>(t)));
                Assert.DoesNotContain(All<TextBlock>(tools), t => t.Text == "Test prints");

                var make = new MakeWindow();
                var content = (FrameworkElement)make.Content;
                make.Content = null;
                content.Measure(new Size(1040, 3000)); content.Arrange(new Rect(0, 0, 1040, 3000)); content.UpdateLayout();
                var makes = All<Button>(content).Where(b => b.Style == make.FindResource("Tile")).ToList();
                Assert.Equal(MakeWindow.Groups.Sum(g => g.Makes.Length), makes.Count);
                Assert.All(makes, t => Assert.Empty(All<Button>(t)));
                Assert.DoesNotContain(All<Button>(content), b => b.Content as string == "Make…");
                make.Close();

                Shot(new ToolsView(), "tools-tab", 1300, 520);
                var again = new MakeWindow();
                var body = (FrameworkElement)again.Content;
                again.Content = null;
                body.Resources.MergedDictionaries.Add(again.Resources);
                Shot(body, "make-something", 1100, 1300);
                again.Close();
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new XunitException("The Tools layout failed: " + failed);
    }
}
