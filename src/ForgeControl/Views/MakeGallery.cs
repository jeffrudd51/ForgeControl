using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Views;

/// <summary>
/// The Make something tiles, one per thing to make, under their headings. Each heading and its tiles are one block,
/// and the blocks wrap, so a wide window puts several groups side by side. Used by the Tools tab and MakeWindow.
/// </summary>
public static class MakeGallery
{
    /// <summary>Fills <paramref name="target"/> (in a tree that has Tiles.xaml) with the group blocks.</summary>
    public static void Fill(Panel target, Func<Window?> owner)
    {
        target.Children.Clear();
        foreach (var group in MakeWindow.Groups)
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            block.Children.Add(new TextBlock
            {
                Text = group.Heading, Style = (Style)target.FindResource("PartHead"), Margin = new Thickness(0, 8, 0, 10),
            });
            var row = new WrapPanel();
            foreach (var make in group.Makes) row.Children.Add(Tile(target, make, owner));
            block.Children.Add(row);
            target.Children.Add(block);
        }
    }

    static Button Tile(FrameworkElement res, MakeWindow.Make make, Func<Window?> owner)
    {
        var panel = new StackPanel();
        panel.Children.Add(new Border
        {
            Height = 172, CornerRadius = new CornerRadius(1, 1, 0, 0),
            Background = new ImageBrush(new BitmapImage(new Uri($"pack://application:,,,/ForgeControl;component/Assets/{make.Picture}"))) { Stretch = Stretch.UniformToFill },
        });
        panel.Children.Add(new TextBlock { Text = make.Title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(14, 13, 14, 0) });
        var tile = new Button { Style = (Style)res.FindResource("MakeTile"), Content = panel, ToolTip = make.About };
        System.Windows.Automation.AutomationProperties.SetName(tile, make.Title);
        // Owned by the main window: closing the picker window must not close the make window.
        tile.Click += (_, _) => new GeneratorWindow(make.Kind) { Owner = owner() }.Show();
        return tile;
    }
}
