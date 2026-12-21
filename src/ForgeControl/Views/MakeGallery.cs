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
            var block = new StackPanel { Margin = new Thickness(0, 0, 18, 6) };
            block.Children.Add(new TextBlock
            {
                Text = group.Heading, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 8, 0, 2),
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
        // The picture is a rounded border's background, so its corners are clipped.
        panel.Children.Add(new Border
        {
            Height = 106, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 0, 8),
            Background = new ImageBrush(new BitmapImage(new Uri($"pack://application:,,,/ForgeControl;component/Assets/{make.Picture}"))) { Stretch = Stretch.UniformToFill },
        });
        panel.Children.Add(new TextBlock { Text = make.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(new TextBlock
        {
            Text = make.About, Style = (Style)res.FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34, Margin = new Thickness(0, 3, 0, 0),
        });
        var tile = new Button { Style = (Style)res.FindResource("MakeTile"), Content = panel, ToolTip = make.About };
        System.Windows.Automation.AutomationProperties.SetName(tile, make.Title);
        // Owned by the main window: closing the picker window must not close the make window.
        tile.Click += (_, _) => new GeneratorWindow(make.Kind) { Owner = owner() }.Show();
        return tile;
    }
}
