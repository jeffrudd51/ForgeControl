using System.Windows;
using System.Windows.Controls;

namespace ForgeControl.Views;

/// <summary>A small "type a name" dialog.</summary>
public static class Prompt
{
    /// <summary>Returns the text entered, or null if cancelled. <paramref name="suggestion"/> (if different) is offered as a one-click fill.</summary>
    public static string? Ask(Window? owner, string title, string label, string value, string? suggestion = null, string okText = "Save")
    {
        var box = new TextBox { Text = value, FontSize = 15, Margin = new Thickness(0, 6, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        var ok = new Button { Content = okText, Padding = new Thickness(22, 6, 22, 6), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        if (!string.IsNullOrWhiteSpace(suggestion) && suggestion != value)
        {
            var use = new Button { Content = $"Use \"{suggestion}\"", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            use.Click += (_, _) => { box.Text = suggestion; box.Focus(); box.SelectAll(); };
            panel.Children.Add(use);
        }
        panel.Children.Add(buttons);

        var w = new Window
        {
            Title = title, Content = panel, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner, ShowInTaskbar = false,
        };
        WindowHelper.KeepOwnerInFront(w);
        ok.Click += (_, _) => { if (box.Text.Trim().Length > 0) w.DialogResult = true; };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text.Trim() : null;
    }
}
