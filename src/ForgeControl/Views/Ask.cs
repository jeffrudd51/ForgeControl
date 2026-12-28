using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.ViewModels;

namespace ForgeControl;

/// <summary>
/// ForgeControl's own message box: the same calls as MessageBox.Show, but in the app's look (its theme, a heading,
/// an icon, the accent button) instead of the plain Windows prompt.
/// </summary>
public static class Ask
{
    public static MessageBoxResult Show(string text, string caption = "ForgeControl", MessageBoxButton buttons = MessageBoxButton.OK,
                                        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(null, text, caption, buttons, image, defaultResult);

    public static MessageBoxResult Show(Window? owner, string text, string caption = "ForgeControl", MessageBoxButton buttons = MessageBoxButton.OK,
                                        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                  ?? (Application.Current?.MainWindow is { IsVisible: true } m ? m : null);

        var result = buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.YesNoCancel or MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK,
        };

        var w = new Window
        {
            Title = caption,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            MinWidth = 380,
            MaxWidth = 560,
            ShowInTaskbar = owner == null,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
        };
        try { w.Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/ForgeControl;component/Assets/app.ico")); } catch { }

        // [icon] Heading
        //        Message
        //                         [No] [Yes]
        var grid = new Grid { Margin = new Thickness(24, 20, 24, 18) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var (glyph, brush) = image switch
        {
            MessageBoxImage.Warning => ("", Colors2.Amber),
            MessageBoxImage.Error => ("", Colors2.Red),
            MessageBoxImage.Question => ("", Colors2.Blue),
            MessageBoxImage.Information => ("", Colors2.Blue),
            _ => ((string?)null, (Brush?)null),
        };
        if (glyph != null)
        {
            var icon = new TextBlock
            {
                Text = glyph, FontSize = 26, Foreground = brush, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top,
                FontFamily = Application.Current?.TryFindResource("Icons") as FontFamily ?? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            };
            Grid.SetRowSpan(icon, 2);
            grid.Children.Add(icon);
        }

        var heading = new TextBlock { Text = caption, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 8) };
        Grid.SetColumn(heading, 1);
        grid.Children.Add(heading);

        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20, MaxWidth = 460 };
        Grid.SetColumn(body, 1);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        Grid.SetRow(row, 2);
        Grid.SetColumnSpan(row, 2);
        grid.Children.Add(row);

        var accent = Application.Current?.TryFindResource("AccentButtonStyle") as Style;
        void Add(string label, MessageBoxResult r, bool primary)
        {
            var b = new Button { Content = label, MinWidth = 96, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(8, 0, 0, 0) };
            if (primary && accent != null) b.Style = accent;
            b.IsDefault = defaultResult == MessageBoxResult.None ? primary : defaultResult == r;
            b.IsCancel = r is MessageBoxResult.No or MessageBoxResult.Cancel || (buttons == MessageBoxButton.OK);
            b.Click += (_, _) => { result = r; w.Close(); };
            row.Children.Add(b);
        }
        switch (buttons)
        {
            case MessageBoxButton.YesNo:
                Add("No", MessageBoxResult.No, false); Add("Yes", MessageBoxResult.Yes, true); break;
            case MessageBoxButton.YesNoCancel:
                Add("Cancel", MessageBoxResult.Cancel, false); Add("No", MessageBoxResult.No, false); Add("Yes", MessageBoxResult.Yes, true); break;
            case MessageBoxButton.OKCancel:
                Add("Cancel", MessageBoxResult.Cancel, false); Add("OK", MessageBoxResult.OK, true); break;
            default:
                Add("OK", MessageBoxResult.OK, true); break;
        }

        w.Content = grid;
        // The safe answer has the keyboard focus when it's the default (e.g. "No" for Cancel print).
        w.Loaded += (_, _) => (row.Children.OfType<Button>().FirstOrDefault(b => b.IsDefault) ?? row.Children.OfType<Button>().Last()).Focus();
        w.ShowDialog();
        return result;
    }
}
