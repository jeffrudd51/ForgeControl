using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// The Spools tab: every tracked spool, where it is (which printer and slot, or on the shelf), how much is left and its
/// pressure advance. The list lives on the server; a client asks for it.
/// </summary>
public partial class SpoolsView : UserControl
{
    List<SpoolRecord> _spools = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    bool _dirty;
    string _shownKey = "";

    public SpoolsView()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) =>
        {
            // The server's list changes as prints use filament: redraw now and then while shown (a client asks again).
            if (App.Settings.IsClient) await LoadAsync();
            else if (_dirty || ShopFilter.IsChecked == true) { _dirty = false; await LoadAsync(); }
        };
        Loaded += (_, _) => { if (App.Spools != null) App.Spools.Changed += OnBookChanged; };
        Unloaded += (_, _) => { if (App.Spools != null) App.Spools.Changed -= OnBookChanged; };
        IsVisibleChanged += (_, _) => { if (IsVisible) _timer.Start(); else _timer.Stop(); };
        DefaultPriceBox.Text = Costing.Money(App.Settings.FilamentPricePerKg);
    }

    // ---- prices -----------------------------------------------------------------------------------

    /// <summary>"$22", "22.50", "22,50 €": a price typed in, or null.</summary>
    public static double? ParsePrice(string text)
    {
        var t = new string(text.Where(c => char.IsDigit(c) || c is '.' or ',').ToArray());
        if (t.Length == 0) return null;
        var sep = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.CurrencyDecimalSeparator;
        // "22,50" where the decimal mark is a point (or the other way round): read the last mark as the decimal one.
        var last = Math.Max(t.LastIndexOf('.'), t.LastIndexOf(','));
        if (last >= 0 && t.Length - last - 1 is 1 or 2) t = t[..last].Replace(".", "").Replace(",", "") + "." + t[(last + 1)..];
        else t = t.Replace(".", "").Replace(",", "");
        return double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : null;
    }

    void DefaultPrice_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) DefaultPrice_Changed(sender, e);
    }

    void DefaultPrice_Changed(object sender, RoutedEventArgs e)
    {
        if (ParsePrice(DefaultPriceBox.Text) is { } v && Math.Abs(v - App.Settings.FilamentPricePerKg) > 0.001)
        {
            App.Settings.FilamentPricePerKg = v;
            App.Settings.Save();
            StatusText.Text = $"Spools without a price now count as {Costing.Money(v)} per kg.";
            Show(force: true);
        }
        DefaultPriceBox.Text = Costing.Money(App.Settings.FilamentPricePerKg);
    }

    /// <summary>The price row on a card: what it cost and per kg, and a box to set it.</summary>
    FrameworkElement PriceRow(SpoolRecord s)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var box = new TextBox { Width = 80, Padding = new Thickness(6, 2, 6, 2), Visibility = Visibility.Collapsed,
                                Text = s.Price > 0 ? s.Price.ToString("0.00") : "", ToolTip = "What this spool cost (empty for none)" };
        System.Windows.Automation.AutomationProperties.SetName(box, "Spool price");
        var text = new TextBlock
        {
            Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center,
            Text = s.Price > 0 ? $"Cost {Costing.Money(s.Price)}  ·  {Costing.Money(s.Price / Math.Max(1, s.SizeG) * 1000)} per kg  ·  {Costing.Money(s.Price * s.Fraction)} left"
                                 + (s.PriceSource is { Length: > 0 } src ? $"  ·  same as the {src}" : "")
                               : $"No price set ({Costing.Money(App.Settings.FilamentPricePerKg)} per kg is used)",
            TextWrapping = TextWrapping.Wrap,
        };
        // Amazon, searched for this filament: today's price, in one click.
        if (StorePrices.SearchUrl(s.Brand, s.Material, s.Subtype) is { } url)
        {
            var look = new Button { Content = "Find price", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0),
                                    ToolTip = $"Search Amazon for {s.Name}" };
            look.Click += (_, _) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception ex) { StatusText.Text = "Couldn't open Amazon: " + PlainError.Text(ex); return; }
                StatusText.Text = $"Opened Amazon. Type what it costs with {(s.Price > 0 ? "Change" : "Set price")}: every later spool of {s.Name} gets that price too.";
            };
            DockPanel.SetDock(look, Dock.Right);
            row.Children.Add(look);
        }
        var edit = new Button { Content = s.Price > 0 ? "Change" : "Set price", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0) };
        async Task Commit()
        {
            box.Visibility = Visibility.Collapsed;
            if (ParsePrice(box.Text) is not { } v) { if (box.Text.Trim().Length > 0) StatusText.Text = "That isn't a price."; else await EditAsync(new SpoolEdit(s.Code, "price", Price: 0)); return; }
            if (Math.Abs(v - s.Price) > 0.001) await EditAsync(new SpoolEdit(s.Code, "price", Price: v));
        }
        edit.Click += async (_, _) =>
        {
            if (box.Visibility == Visibility.Visible) { await Commit(); return; }
            box.Visibility = Visibility.Visible;
            edit.Content = "Save";
            box.Focus(); box.SelectAll();
        };
        box.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await Commit(); };
        DockPanel.SetDock(edit, Dock.Right);
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(edit);
        row.Children.Add(box);
        row.Children.Add(text);
        return row;
    }

    void OnBookChanged() => _dirty = true;

    public async void Reload() => await LoadAsync();

    async Task LoadAsync()
    {
        try
        {
            _spools = App.Settings.IsClient ? await HubClient.SpoolsAsync() : App.Spools.All.ToList();
            if (App.Settings.IsClient) Costing.Note(_spools);
            if (ShopFilter.IsChecked == true) await LoadShopAsync();
            if (StatusText.Text.StartsWith("Couldn't")) StatusText.Text = "";
        }
        catch (Exception e) { StatusText.Text = "Couldn't get the spools from the server: " + PlainError.Text(e); }
        Show();
    }

    async void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (ShopFilter.IsChecked == true) await LoadAsync();
        Show(force: true);
    }

    // ---- to buy ----------------------------------------------------------------------------------

    ShopList _shop = new([], 0, 0);
    string _shopKey = "";

    async Task LoadShopAsync() =>
        _shop = App.Settings.IsClient ? await HubClient.ShoppingAsync() : ShoppingList.Build(App.Runs.Needs(), App.Spools.All);

    /// <summary>Draws this list (the tab's own call, and a test's).</summary>
    internal void ShowShop(ShopList list)
    {
        _shop = list;
        ShopPanel.Visibility = Visibility.Visible;
        ShowShop();
    }

    void ShowShop()
    {
        var key = string.Join("|", _shop.Rows.Select(r => r.State + r.Name + r.Color + r.Why)) + _shop.Plates;
        if (key == _shopKey && ShopPanel.Children.Count > 0) return;
        _shopKey = key;
        ShopPanel.Children.Clear();
        ShopPanel.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10),
            Text = (_shop.Plates == 0 ? "Nothing is waiting in the queue." : $"{_shop.Plates} plate{(_shop.Plates == 1 ? "" : "s")} in the queue will use about {SpoolBook.Grams(_shop.Needed)}.")
                   + (_shop.Rows.Count == 0 ? " Every spool has enough." : ""),
        });
        foreach (var r in _shop.Rows) ShopPanel.Children.Add(ShopCard(r));
        if (_shop.Rows.Count == 0) return;
        var copy = new Button { Content = "Copy the list", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(ShoppingList.Text(_shop)); StatusText.Text = "Copied."; }
            catch (Exception ex) { StatusText.Text = "It wasn't copied: " + PlainError.Text(ex); }
        };
        ShopPanel.Children.Add(copy);
    }

    Border ShopCard(ShopRow r)
    {
        var row = new DockPanel();
        var spool = new Spool { Width = 40, Height = 40, Color = Colors2.FromHex(r.Color) ?? Brushes.Gray, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(spool, Dock.Left);
        row.Children.Add(spool);
        if (StorePrices.SearchUrl(r.Brand, r.Brand.Length > 0 ? r.Material : r.Name, r.Subtype) is { } url)
        {
            var find = new Button { Content = "Find it", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = $"Search Amazon for {r.Name}" };
            find.Click += (_, _) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Exception ex) { StatusText.Text = "Couldn't open Amazon: " + PlainError.Text(ex); }
            };
            DockPanel.SetDock(find, Dock.Right);
            row.Children.Add(find);
        }
        var tag = new TextBlock
        {
            Text = r.State switch { "buy" => "Buy", "unknown" => "Check", _ => "Soon" }, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = r.State == "buy" ? Colors2.Red : Colors2.Amber, Margin = new Thickness(12, 0, 0, 0),
        };
        DockPanel.SetDock(tag, Dock.Right);
        row.Children.Add(tag);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = r.Name.Length > 0 ? r.Name : r.Material, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = r.Why, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        if (r.Plates.Count > 0)
            text.Children.Add(new TextBlock { Text = "For " + string.Join(" · ", r.Plates), Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(text);
        return new Border
        {
            Child = row, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("CardBackgroundFillColorDefaultBrush"), BorderBrush = (Brush)FindResource("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        };
    }


    void Show(bool force = false)
    {
        if (!App.Settings.IsClient && App.Spools != null) _spools = App.Spools.All.ToList();
        var shown = _spools.Where(s =>
                LoadedFilter.IsChecked == true ? s.Loaded :
                ShelfFilter.IsChecked == true ? !s.Loaded :
                LowFilter.IsChecked != true || s.Low)
            .OrderByDescending(s => s.Loaded).ThenBy(s => s.Printer).ThenBy(s => s.Where).ThenBy(s => s.Material).ThenBy(s => s.Grams)
            .ToList();

        var total = _spools.Sum(s => s.Grams);
        var low = _spools.Count(s => s.Low);
        SummaryText.Text = _spools.Count == 0 ? "Spools"
            : $"{_spools.Count} spool{(_spools.Count == 1 ? "" : "s")}  ·  {SpoolBook.Grams(total)} of filament" +
              $" (about {Costing.Money(_spools.Sum(s => s.Grams * (Costing.PerGram(s) ?? Costing.DefaultPerGram)))})" +
              (low > 0 ? $"  ·  {low} running low" : "");
        var shop = ShopFilter.IsChecked == true;
        EmptyPanel.Visibility = _spools.Count == 0 && !shop ? Visibility.Visible : Visibility.Collapsed;
        ShopPanel.Visibility = shop ? Visibility.Visible : Visibility.Collapsed;
        Cards.Visibility = shop ? Visibility.Collapsed : Visibility.Visible;
        if (shop) { ShowShop(); return; }

        // Rebuild only when something shown changed (grams to the gram).
        var key = string.Join("|", shown.Select(s => $"{s.Code}:{s.Grams:0}:{s.SizeG}:{s.Price}:{s.PriceSource}:{s.Loaded}:{s.Printer}:{s.Where}:{s.Measuring}:{string.Join(",", s.Pa.Values)}"));
        MeasureAllButton.Visibility = _spools.Any(s => s.Loaded) ? Visibility.Visible : Visibility.Collapsed;
        if (!force && key == _shownKey) return;
        _shownKey = key;
        Cards.Children.Clear();
        foreach (var s in shown) Cards.Children.Add(Card(s));
        if (_spools.Count > 0 && shown.Count == 0)
            Cards.Children.Add(new TextBlock { Text = "None here.", Style = (Style)FindResource("Caption"), Margin = new Thickness(8) });
    }

    Border Card(SpoolRecord s)
    {
        var brush = Colors2.FromHex("#" + s.Color) ?? Brushes.Gray;
        var panel = new StackPanel();

        var top = new DockPanel();
        var spool = new Spool { Width = 46, Height = 46, Color = brush, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(spool, Dock.Left);
        top.Children.Add(spool);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = s.Name.Length > 0 ? s.Name : "Spool", FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = s.Name });
        var where = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        where.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Fill = s.Loaded ? Colors2.Green : Colors2.Gray,
        });
        where.Children.Add(new TextBlock
        {
            Text = s.Loaded ? $"{s.Printer}  ·  {s.Where}" : s.Printer is { Length: > 0 } p ? $"On the shelf  ·  last in {p}, {s.Seen:MMM d}" : "On the shelf",
            Style = (Style)FindResource("Caption"), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        names.Children.Add(where);
        top.Children.Add(names);
        panel.Children.Add(top);

        panel.Children.Add(new ProgressBar
        {
            Height = 6, Margin = new Thickness(0, 12, 0, 0), Minimum = 0, Maximum = 100, Value = s.Fraction * 100,
            Foreground = s.Low ? Colors2.Amber : brush.Color() is { } c && Luma(c) < 0.85 ? brush : Colors2.Blue,
        });
        panel.Children.Add(new TextBlock
        {
            Margin = new Thickness(0, 6, 0, 0),
            Inlines =
            {
                new System.Windows.Documents.Run($"About {SpoolBook.Grams(s.Grams)} left") { FontWeight = FontWeights.SemiBold, Foreground = s.Low ? Colors2.Amber : (Brush)FindResource("TextFillColorPrimaryBrush") },
                new System.Windows.Documents.Run($"  of {SpoolBook.Grams(s.SizeG)}") { Foreground = (Brush)FindResource("TextFillColorSecondaryBrush") },
            },
        });
        panel.Children.Add(PriceRow(s));
        if (s.Pa.Count > 0)
            panel.Children.Add(new TextBlock
            {
                Text = "Pressure advance " + string.Join(", ", s.Pa.OrderBy(kv => kv.Key).Select(kv => $"{kv.Value:0.####} ({Nozzle(kv.Key)})")),
                Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap,
            });

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var full = new Button { Content = "How full is it?", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0),
                                ToolTip = "Correct the estimate: pick roughly how much is left" };
        full.Click += (_, _) => FullnessMenu(full, s).IsOpen = true;
        buttons.Children.Add(full);
        if (s.Loaded || s.Measuring)
        {
            var pa = new Button
            {
                Content = s.Measuring ? "Measuring…" : "Measure PA", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0),
                IsEnabled = !s.Measuring,
                ToolTip = "The printer measures this spool's pressure advance itself, on the toolhead it's loaded in (its own flow calibration, " +
                          "a few minutes, no test print), and stores it on the spool. The printer uses it whenever this spool loads.",
            };
            pa.Click += async (_, _) => await EditAsync(new SpoolEdit(s.Code, "measure_pa"));
            buttons.Children.Add(pa);
        }
        var used = new Button { Content = "Delete", Padding = new Thickness(12, 4, 12, 4), ToolTip = "Used up, or not yours any more: take it off the list and off the printers" };
        used.Click += (_, _) => UsedUp(s);
        buttons.Children.Add(used);
        panel.Children.Add(buttons);

        return new Border
        {
            Child = panel, Width = 330, Margin = new Thickness(8), Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = (Brush)FindResource("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        };
    }

    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
    static string Nozzle(string key) => key.Split('_')[0] + " mm" + (key.Contains("_high") ? " HF" : "");

    ContextMenu FullnessMenu(Button owner, SpoolRecord s)
    {
        var menu = new ContextMenu { PlacementTarget = owner };
        foreach (var (text, part) in new[] { ("Full", 1.0), ("About ¾", 0.75), ("About ½", 0.5), ("About ¼", 0.25), ("Nearly empty", 0.05) })
        {
            var item = new MenuItem { Header = $"{text}  ({SpoolBook.Grams(Math.Round(s.SizeG * part))})" };
            item.Click += async (_, _) => await EditAsync(new SpoolEdit(s.Code, "grams", Math.Round(s.SizeG * part)));
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var size = new MenuItem { Header = "Spool size when new" };
        foreach (var g in new[] { 250, 500, 750, 1000, 2000, 3000 })
        {
            var item = new MenuItem { Header = SpoolBook.Grams(g), IsCheckable = true, IsChecked = s.SizeG == g };
            item.Click += async (_, _) => await EditAsync(new SpoolEdit(s.Code, "grams", Math.Min(s.Grams, g), g));
            size.Items.Add(item);
        }
        menu.Items.Add(size);
        return menu;
    }

    void UsedUp(SpoolRecord s)
    {
        if (Ask.Show(Window.GetWindow(this)!, $"Delete {s.Name}?\n\nIt comes off this list and off the printers' spool lists. " +
                            "If you put it back in, it's tracked again only after you set how full it is.",
                            "Delete spool", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _ = EditAsync(new SpoolEdit(s.Code, "remove"));
    }

    /// <summary>Every spool in a printer without a measured pressure advance: one after another per printer.</summary>
    async void MeasureAll_Click(object sender, RoutedEventArgs e)
    {
        var todo = _spools.Where(s => s.Loaded && !s.Measuring && s.Pa.Count == 0).ToList();
        if (todo.Count == 0) { StatusText.Text = "Every spool in a printer has its pressure advance already. Use Measure PA on a spool to measure it again."; return; }
        var started = 0;
        var notes = new List<string>();
        foreach (var s in todo)
        {
            try
            {
                if (App.Settings.IsClient) await HubClient.EditSpoolAsync(new SpoolEdit(s.Code, "measure_pa"));
                else await App.Spools.EditAsync(new SpoolEdit(s.Code, "measure_pa"), ((App)Application.Current).Printers);
                started++;
            }
            catch (Exception ex) { notes.Add($"{s.Name}: {PlainError.Text(ex)}"); }
        }
        StatusText.Text = (started > 0 ? $"Measuring {started} spool{(started == 1 ? "" : "s")}, one at a time per printer (a few minutes each). " : "") +
                          string.Join(" ", notes);
        await LoadAsync();
        Show(force: true);
    }

    async Task EditAsync(SpoolEdit e)
    {
        try
        {
            var reply = App.Settings.IsClient
                ? (await HubClient.EditSpoolAsync(e)).Message
                : await App.Spools.EditAsync(e, ((App)Application.Current).Printers);
            StatusText.Text = reply;
        }
        catch (Exception ex) { StatusText.Text = "It wasn't changed: " + PlainError.Text(ex); }
        await LoadAsync();
        Show(force: true);
    }
}

static class BrushColor
{
    public static Color? Color(this Brush b) => b is SolidColorBrush sc ? sc.Color : null;
}
