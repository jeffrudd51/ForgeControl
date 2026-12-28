using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>Picks when a plate starts by itself: a day, a time, when it would be done, and "the bed is clear".</summary>
public static class StartLaterPopup
{
    public static void Show(FrameworkElement anchor, string printer, double seconds, Action<DateTime> set)
    {
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true };
        popup.Child = Build(printer, seconds, DateTime.Now, at => { popup.IsOpen = false; set(at); });
        popup.IsOpen = true;
    }

    internal static Border Build(string printer, double seconds, DateTime now, Action<DateTime> set)
    {
        var day = new ComboBox { Width = 130, Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(day, "Day");
        var time = new ComboBox { Width = 120, MaxDropDownHeight = 300 };
        System.Windows.Automation.AutomationProperties.SetName(time, "Time");
        var done = new TextBlock { Margin = new Thickness(0, 10, 0, 0), Foreground = (Brush)Application.Current.FindResource("TextFillColorSecondaryBrush") };
        var clear = new CheckBox { Content = $"{printer}'s bed is clear", Margin = new Thickness(0, 10, 0, 0) };
        var go = new Button { Content = "Start then", Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(0, 12, 0, 0), IsEnabled = false,
                              HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.FindResource("AccentButtonStyle") };

        var days = Enumerable.Range(0, 7).Select(i => now.Date.AddDays(i)).Where(d => StartLater.Times(d, now).Count > 0).ToList();
        foreach (var d in days)
            day.Items.Add(new ComboBoxItem { Content = d == now.Date ? "Today" : d == now.Date.AddDays(1) ? "Tomorrow" : $"{d:dddd}", Tag = d });

        DateTime? At() => (time.SelectedItem as ComboBoxItem)?.Tag as DateTime?;
        void Say()
        {
            done.Text = At() is { } at && seconds > 0 ? $"Done about {StartLater.Say(at.AddSeconds(seconds), now)}" : "";
            go.IsEnabled = clear.IsChecked == true && At() != null;
        }
        day.SelectionChanged += (_, _) =>
        {
            var keep = At()?.TimeOfDay;
            time.Items.Clear();
            foreach (var t in StartLater.Times((DateTime)((ComboBoxItem)day.SelectedItem).Tag, now)) time.Items.Add(new ComboBoxItem { Content = $"{t:h:mm tt}", Tag = t });
            time.SelectedItem = time.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((DateTime)i.Tag).TimeOfDay == keep) ?? time.Items[0];
        };
        time.SelectionChanged += (_, _) => Say();
        clear.Click += (_, _) => Say();
        go.Click += (_, _) => { if (At() is { } at) set(at); };
        day.SelectedIndex = 0;

        var panel = new StackPanel { Children =
        {
            new TextBlock { Text = "Start later", Foreground = (Brush)Application.Current.FindResource("TextFillColorPrimaryBrush"), FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 10) },
            new StackPanel { Orientation = Orientation.Horizontal, Children = { day, time } },
            done, clear, go,
        } };
        return new Border { Child = panel, Padding = new Thickness(16), Margin = new Thickness(8), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                            Background = (Brush)Application.Current.FindResource("SolidBackgroundFillColorBaseBrush"),
                            BorderBrush = (Brush)Application.Current.FindResource("CardStrokeColorDefaultBrush") };
    }
}
