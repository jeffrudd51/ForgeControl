using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Views;
using Xunit;
using Xunit.Sdk;

namespace ForgeControl.Tests;

/// <summary>
/// The Tools tab is tiles: a tool tile each across the top, stretching to the tab's width, and the Make something tiles
/// below them, each one button with no button inside it. FORGECONTROL_UI_SHOTS (a folder) also saves pictures of the
/// tab at two widths and of the Make something window, drawn off screen, to look at.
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

    static void Lay(FrameworkElement e, double w, double h)
    {
        e.Width = w; e.Height = h;
        e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout();
        // SizeChanged sets the tool columns; lay out once more with them.
        e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout();
    }

    static void Shot(FrameworkElement e, string name, double w, double h)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = e };
        Lay(host, w, h);
        var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var s = File.Create(Path.Combine(dir, name + ".png"));
        enc.Save(s);
    }

    [Fact]
    public void The_tools_stretch_across_and_every_make_is_one_tile_on_the_tab()
    {
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                var tools = new ToolsView();
                Lay(tools, 1900, 1000);
                var grid = Assert.IsType<UniformGrid>(tools.FindName("ToolGrid"));
                Assert.Equal(5, grid.Columns);                                   // a wide tab: all five in one row
                var toolTiles = All<Button>(tools).Where(b => b.Style == tools.FindResource("ToolTile")).ToList();
                Assert.Equal(5, toolTiles.Count);
                Assert.All(toolTiles, t => Assert.InRange(t.ActualWidth, 340, 400));   // they fill the width
                var makeTiles = All<Button>(tools).Where(b => b.Style == tools.FindResource("MakeTile")).ToList();
                Assert.Equal(MakeWindow.Groups.Sum(g => g.Makes.Length), makeTiles.Count);
                Assert.All(toolTiles.Concat(makeTiles), t => Assert.Empty(All<Button>(t)));
                Assert.DoesNotContain(All<TextBlock>(tools), t => t.Text == "Test prints");

                Lay(tools, 900, 1000);
                Assert.Equal(3, grid.Columns);                                   // a narrow one wraps them, wide enough for their words
                foreach (var t in All<Button>(tools).Where(b => b.Style == tools.FindResource("ToolTile")).SelectMany(All<TextBlock>))
                {
                    t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    Assert.True(t.DesiredSize.Width <= 280 - 36, $"\"{t.Text}\" is {t.DesiredSize.Width:0} wide");
                }

                var make = new MakeWindow();
                var content = (FrameworkElement)make.Content;
                make.Content = null;
                content.Resources.MergedDictionaries.Add(make.Resources);
                Lay(content, 1080, 3000);
                Assert.Equal(makeTiles.Count, All<Button>(content).Count(b => b.Style == content.FindResource("MakeTile")));
                make.Close();

                Shot(new ToolsView(), "tools-tab-wide", 1980, 1060);
                Shot(new ToolsView(), "tools-tab-narrow", 1100, 1300);
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new XunitException("The Tools layout failed: " + failed);
    }
}
