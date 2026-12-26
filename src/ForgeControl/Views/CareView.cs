using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Printer care, in the Stats tab: a card per printer with each job, how far along it is, Done, and how often to be reminded.</summary>
public sealed class CareView : UserControl
{
    readonly StackPanel _body = new() { Margin = new Thickness(22, 0, 22, 14), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };

    public CareView()
    {
        Content = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _status.SetResourceReference(StyleProperty, "Caption");
        void OnChanged() { if (IsVisible) Reload(); }
        Loaded += (_, _) => { if (App.Care != null && !App.Settings.IsClient) App.Care.Changed += OnChanged; };
        Unloaded += (_, _) => { if (App.Care != null) App.Care.Changed -= OnChanged; };
    }

    public async void Reload()
    {
        try { Fill(App.Settings.IsClient ? await HubClient.CareAsync() : App.Care.View(DateTime.Now)); }
        catch (Exception e) { _status.Text = "Couldn't get the care list from the server: " + PlainError.Text(e); if (_body.Children.Count == 0) _body.Children.Add(_status); }
    }

    Brush Ink(string key) => (Brush)FindResource(key);

    public void Fill(IReadOnlyList<CarePrinter> printers)
    {
        _body.Children.Clear();
        if (_status.Text.Length == 0)
            _status.Text = "Turn the printer off and let it cool before you clean or grease anything. Press Done when a job is done, and the count starts again.";
        _body.Children.Add(_status);
        if (printers.Count == 0) _body.Children.Add(new TextBlock { Text = "No printers yet." });
        foreach (var p in printers) _body.Children.Add(Card(p));
    }

    Border Card(CarePrinter p)
    {
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var guide = new Button { Content = "The maker's guide", Padding = new Thickness(10, 3, 10, 3), ToolTip = p.Link };
        guide.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p.Link) { UseShellExecute = true }); }
            catch (Exception ex) { _status.Text = "Couldn't open the guide: " + PlainError.Text(ex); }
        };
        DockPanel.SetDock(guide, Dock.Right);
        head.Children.Add(guide);
        head.Children.Add(new TextBlock { Text = p.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new TextBlock
        {
            Text = p.Known ? $"{p.Hours:N0} hours and {p.Grams / 1000:N1} kg printed" : "Not counted yet: it starts once the printer is online.",
            Style = (Style)FindResource("Caption"), Margin = new Thickness(14, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(head);
        foreach (var r in p.Rows) panel.Children.Add(Row(r));
        return new Border
        {
            Child = panel, Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(18, 14, 18, 8), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Background = Ink("CardBackgroundFillColorDefaultBrush"), BorderBrush = Ink("CardStrokeColorDefaultBrush"),
        };
    }

    FrameworkElement Row(CareRow r)
    {
        var g = new Grid { Margin = new Thickness(0, 9, 0, 9) };
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(230), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });

        var what = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
        what.Children.Add(new TextBlock { Text = r.Name + (r.Due ? "  ·  due now" : ""), FontWeight = FontWeights.SemiBold, Foreground = r.Due ? Colors2.Amber : Ink("TextFillColorPrimaryBrush") });
        what.Children.Add(new TextBlock { Text = r.How, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        g.Children.Add(what);

        var when = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        when.Children.Add(new TextBlock { Text = $"{r.Every} · {r.Used}", TextWrapping = TextWrapping.Wrap });
        when.Children.Add(new ProgressBar { Height = 5, Margin = new Thickness(0, 5, 0, 5), Maximum = 1, Value = r.Fraction, Foreground = r.Due ? Colors2.Amber : Colors2.Blue, Visibility = r.Off ? Visibility.Collapsed : Visibility.Visible });
        when.Children.Add(new TextBlock { Text = r.Last, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(when, 1);
        g.Children.Add(when);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        var done = new Button { Content = "Done", Padding = new Thickness(14, 5, 14, 5), ToolTip = $"{r.Name} on {r.Printer}: done today" };
        System.Windows.Automation.AutomationProperties.SetName(done, $"{r.Name} on {r.Printer} is done");
        done.Click += async (_, _) => await EditAsync(new CareEdit(r.Printer, r.Key, "done"));
        var often = new Button { Content = "How often", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0), ToolTip = $"From {r.From}" };
        often.Click += (_, _) => Menu(often, r).IsOpen = true;
        buttons.Children.Add(done);
        buttons.Children.Add(often);
        Grid.SetColumn(buttons, 2);
        g.Children.Add(buttons);
        return g;
    }

    ContextMenu Menu(Button owner, CareRow r)
    {
        var menu = new ContextMenu { PlacementTarget = owner };
        void Add(string text, double? every)
        {
            var i = new MenuItem { Header = text, IsChecked = every is { } && text == r.Every || every == 0 && r.Off };
            i.Click += async (_, _) => await EditAsync(new CareEdit(r.Printer, r.Key, "every", every));
            menu.Items.Add(i);
        }
        var kind = App.Settings.Printers.FirstOrDefault(p => p.Name == r.Printer)?.Kind;
        if (PrinterCare.Tasks(kind, 8).FirstOrDefault(t => t.Key == r.Key) is not { } task) return menu;
        Add($"The usual ({PrinterCare.EveryText(task, task.Days + task.Hours + task.Grams).ToLowerInvariant()}, {task.From})", null);
        menu.Items.Add(new Separator());
        foreach (var v in PrinterCare.Choices(task)) Add(PrinterCare.EveryText(task, v), v);
        Add("Never remind me", 0);
        return menu;
    }

    async Task EditAsync(CareEdit e)
    {
        try { _status.Text = App.Settings.IsClient ? (await HubClient.EditCareAsync(e)).Message : App.Care.Edit(e, DateTime.Now); }
        catch (Exception ex) { _status.Text = "It wasn't saved: " + PlainError.Text(ex); }
        Reload();
        (Application.Current.MainWindow as MainWindow)?.CareChanged();
    }
}
