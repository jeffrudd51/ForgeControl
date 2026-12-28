using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// The Queue tab: every plate waiting to print, per printer in the order they'll go, plus each project's "any free
/// printer" pool. Reorder, give a plate to another printer, take it off, or start the next one now. On a client it
/// shows and changes the server's queue.
/// </summary>
public partial class QueueView : UserControl
{
    /// <summary>The look was switched: colors picked in code are picked again.</summary>
    public void Repaint() { if (_shown) Build(); }

    void Mode_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.QueueAsList = !App.Settings.QueueAsList;
        App.Settings.Save();
        Build();
    }

    bool _shown, _busy, _loading;
    /// <summary>The queue was read at least once, so "nothing in it" is known and not a guess.</summary>
    internal bool _read;
    List<QueueItem> _items = new();
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly Dictionary<string, ImageSource?> _thumbs = new();
    string _printerKey = "";

    static App TheApp => (App)Application.Current;
    static bool Remote => App.Settings.IsClient;
    static string ServerName => App.Settings.HubName ?? "the server";

    public QueueView()
    {
        InitializeComponent();
        _poll.Tick += (_, _) => { if (!_busy) _ = ReloadAsync(); };
    }

    /// <summary>The tab was shown or hidden: keep up to date only while it's on screen.</summary>
    public void SetShown(bool shown)
    {
        if (shown == _shown) return;
        _shown = shown;
        if (shown)
        {
            if (!Remote) App.Runs.Changed += OnRunsChanged;
            foreach (var p in TheApp.Printers) p.Changed += OnPrinterChanged;
            _poll.IsEnabled = Remote;
            _ = ReloadAsync();
        }
        else
        {
            App.Runs.Changed -= OnRunsChanged;
            foreach (var p in TheApp.Printers) p.Changed -= OnPrinterChanged;
            _poll.IsEnabled = false;
        }
    }

    void OnRunsChanged(string folder) => Dispatcher.BeginInvoke(new Action(() => { if (!_busy) _ = ReloadAsync(); }));

    // Printers report several times a second: redraw only when what this view shows of them changes.
    void OnPrinterChanged() => Dispatcher.BeginInvoke(() =>
    {
        var key = PrinterKey();
        if (key != _printerKey) Build();
    });

    static string PrinterKey() => string.Join("|", TheApp.Printers.Select(p => $"{p.Name}{p.IsOnline}{p.PrintState}{p.CanStartPrint}{(int)(p.Progress * 100)}"));

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    async Task ReloadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            if (Remote)
            {
                if (!AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.9.32"))
                {
                    _items = new();
                    ShowError($"{ServerName} runs an older ForgeControl without the Queue. Update {ServerName} to 0.9.32 or newer.");
                    Build();
                    return;
                }
                _items = await HubClient.QueueListAsync();
            }
            else _items = App.Runs.Snapshot();
            _read = true;
            ShowError(null);
        }
        catch (Exception e) { ShowError(Remote ? $"Couldn't reach {ServerName}: {PlainError.Text(e)}" : PlainError.Text(e)); }
        finally { _loading = false; }
        Build();
    }

    void ShowError(string? text)
    {
        ErrorText.Text = text ?? "";
        ErrorText.Foreground = Colors2.Red;
        ErrorText.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- drawing -----------------------------------------------------------------------------

    void Build()
    {
        _printerKey = PrinterKey();
        Cards.Children.Clear();
        var waiting = _items.Where(i => i.Status == "queued").ToList();
        var secs = waiting.Sum(i => i.Seconds);
        if (ShowEmpty(waiting.Count == 0)) return;
        SummaryText.Text = $"{waiting.Count} plate{(waiting.Count == 1 ? "" : "s")}, {Dur(secs)} of printing, {waiting.Sum(i => i.WeightG):0} g";
        var line = !App.Settings.QueueAsList;
        ModeButton.Content = line ? "Show as a list" : "Show the timeline";
        ListScroller.Visibility = line ? Visibility.Collapsed : Visibility.Visible;
        LineScroller.Visibility = line ? Visibility.Visible : Visibility.Collapsed;
        if (line) { DrawLine(); return; }

        foreach (var p in TheApp.Printers) Cards.Children.Add(PrinterCard(p));

        // Each project's pool: plates any of its printers takes when it's free.
        foreach (var pool in waiting.Where(i => i.For == null).GroupBy(i => i.Folder))
            Cards.Children.Add(PoolCard(pool.OrderBy(i => i.Order).ToList()));
    }

    /// <summary>
    /// Nothing waiting: the page is clear but for a line saying so (what's printing is on the Printers tab). Not when
    /// the queue couldn't be read: then only the error shows, as there may well be plates waiting.
    /// </summary>
    internal bool ShowEmpty(bool empty)
    {
        ModeButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyPanel.Visibility = empty && _read && ErrorText.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (!empty) return false;
        SummaryText.Text = "";
        ListScroller.Visibility = LineScroller.Visibility = Visibility.Collapsed;
        return true;
    }

    Border PrinterCard(PrinterViewModel p)
    {
        var mine = _items.Where(i => i.Status == "queued" && i.For == p.Name).OrderBy(i => i.StartAt == null).ThenBy(i => i.Order).ToList();
        var pools = _items.Where(i => i.Status == "queued" && i.For == null && i.PoolPrinters.Contains(p.Name)).ToList();
        var printing = _items.FirstOrDefault(i => i.Status == "printing" && i.Printer == p.Name);

        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = p.Name, Style = (Style)FindResource("PartHead"), VerticalAlignment = VerticalAlignment.Center });
        var state = !p.IsOnline ? ("Offline", Colors2.Gray)
                  : p.PrintState is "printing" ? ($"Printing {(printing != null ? Title(printing) : p.JobTitle)} · {p.Progress:P0}", Colors2.Green)
                  : p.PrintState is "paused" ? ("Paused", Colors2.Amber)
                  : p.CanStartPrint ? ("Ready", Colors2.Blue)
                  : (PrintProjectWindow.PrinterState(p), (Brush)FindResource("TextFillColorSecondaryBrush"));
        head.Children.Add(new TextBlock { Text = "   " + state.Item1, Foreground = state.Item2, VerticalAlignment = VerticalAlignment.Center,
                                          TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(head);

        if (mine.Count == 0)
            panel.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
                Text = pools.Count > 0 ? $"Nothing queued for {p.Name} alone. It takes plates from the pool below when it's free."
                                       : "Nothing queued.",
            });
        // Start now: the next plate, when the printer can take it.
        var canStart = p.CanStartPrint && !_busy;
        for (var i = 0; i < mine.Count; i++)
            // A plate with a start time stays first: it doesn't move, and nothing moves above it.
            panel.Children.Add(Row(mine[i], i + 1, i == 0 || mine[i - 1].StartAt != null, i == mine.Count - 1 || mine[i].StartAt != null, i == 0 && canStart ? p : null));
        if (mine.Count == 0 && pools.Count > 0 && canStart)
        {
            var first = pools.OrderBy(x => x.Order).First();
            var b = new Button { Content = $"Start {Title(first)} now", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0),
                                 HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)FindResource("AccentButtonStyle") };
            b.Click += (_, _) => _ = StartNowAsync(first, p);
            panel.Children.Add(b);
        }
        return new Border { Style = (Style)FindResource("Card"), Child = panel };
    }

    Border PoolCard(List<QueueItem> plates)
    {
        var panel = new StackPanel();
        var printers = plates[0].PoolPrinters;
        panel.Children.Add(new TextBlock { Text = $"{plates[0].Project}: any free printer", Style = (Style)FindResource("PartHead") });
        panel.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 2, 0, 6), TextWrapping = TextWrapping.Wrap,
            Text = printers.Count == 0 ? "No printer takes these any more: give them to a printer with Move to."
                 : $"{string.Join(" or ", printers)} takes the next of these when it's free (after its own queue).",
        });
        for (var i = 0; i < plates.Count; i++)
            panel.Children.Add(Row(plates[i], i + 1, i == 0, i == plates.Count - 1, null));
        return new Border { Style = (Style)FindResource("Card"), Child = panel };
    }

    static string Title(QueueItem i) => i.MultiPlate ? $"{i.PlateLabel} · {i.Project}" : i.Project;

    FrameworkElement Row(QueueItem item, int place, bool first, bool last, PrinterViewModel? startOn)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock { Text = place.ToString(), FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                                          Foreground = (Brush)FindResource("TextFillColorSecondaryBrush") });

        var img = new Image { Width = 64, Height = 64, Stretch = Stretch.UniformToFill };
        var thumb = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = img,
                                 Background = (Brush)FindResource("SubtleFillColorSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(thumb, 1);
        grid.Children.Add(thumb);
        _ = LoadThumbAsync(item, img);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(new TextBlock { Text = item.MultiPlate ? item.PlateLabel : item.Project, FontWeight = FontWeights.SemiBold, FontSize = 15,
                                          TextTrimming = TextTrimming.CharacterEllipsis });
        var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        sub.Children.Add(new TextBlock { Text = (item.MultiPlate ? $"#{item.Number} {item.Project} · " : "") + $"{Dur(item.Seconds)}, {item.WeightG:0} g",
                                         Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center,
                                         TextTrimming = TextTrimming.CharacterEllipsis });
        foreach (var c in item.Colors)
            sub.Children.Add(new Ellipse { Width = 10, Height = 10, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                                           Fill = Colors2.FromHex(c) ?? Colors2.Gray, Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)) });
        text.Children.Add(sub);
        if (item.StartAt is { } at)
            text.Children.Add(new TextBlock { Text = $"Starts by itself {(at.ToLocalTime().Date == DateTime.Today ? "at " : "")}{StartLater.Say(at.ToLocalTime(), DateTime.Now)}. Keep the bed clear.",
                                              Style = (Style)FindResource("Caption"), Foreground = Colors2.Blue });
        if (item.Moves.Length > 0)
            text.Children.Add(new TextBlock { Text = "Print with " + item.Moves, Style = (Style)FindResource("Caption"), Foreground = Colors2.Amber });
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (startOn != null)
        {
            var start = new Button { Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("AccentButtonStyle") };
            start.Content = new StackPanel { Orientation = Orientation.Horizontal, Children =
            {
                new TextBlock { FontFamily = (FontFamily)FindResource("Icons"), Text = "", Margin = new Thickness(0, 2, 6, 0) },
                new TextBlock { Text = "Start now" },
            }};
            System.Windows.Automation.AutomationProperties.SetName(start, $"Start {Title(item)} on {startOn.Name} now");
            start.Click += (_, _) => _ = StartNowAsync(item, startOn);
            buttons.Children.Add(start);
        }
        if (item.StartAt != null)
            buttons.Children.Add(IconButton("\uE711", $"Don't start {Title(item)} by itself", true, () => _ = EditAsync("startat", item)));
        else if (startOn != null)
        {
            var later = IconButton("\uE823", $"Start {Title(item)} later, by itself", true, () => { });
            later.Click += (_, _) => StartLaterPopup.Show(later, startOn.Name, item.Seconds, t => _ = EditAsync("startat", item, at: t));
            buttons.Children.Add(later);
        }
        buttons.Children.Add(IconButton("", $"Move {Title(item)} up", !first, () => _ = EditAsync("up", item)));
        buttons.Children.Add(IconButton("", $"Move {Title(item)} down", !last, () => _ = EditAsync("down", item)));
        var move = IconButton("", $"Give {Title(item)} to another printer", true, () => { });
        move.Click += (_, _) => MoveMenu(item, move);
        buttons.Children.Add(move);
        buttons.Children.Add(IconButton("", $"Take {Title(item)} off the queue", true, () => _ = EditAsync("remove", item)));
        Grid.SetColumn(buttons, 3);
        grid.Children.Add(buttons);

        return new Border { Child = grid, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 4, 0, 0), CornerRadius = new CornerRadius(3),
                            Background = (Brush)FindResource("SubtleFillColorSecondaryBrush") };
    }

    Button IconButton(string glyph, string name, bool enabled, Action click)
    {
        var b = new Button { Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(4, 0, 0, 0), IsEnabled = enabled && !_busy, ToolTip = name,
                             Content = new TextBlock { FontFamily = (FontFamily)FindResource("Icons"), Text = glyph },
                             Opacity = enabled ? 1 : 0.35 };   // the first can't go up, the last can't go down: make that plain
        ToolTipService.SetShowOnDisabled(b, true);
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    void MoveMenu(QueueItem item, Button anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var p in TheApp.Printers.Where(p => p.Name != item.For))
        {
            var mi = new MenuItem { Header = $"To {p.Name}'s queue" };
            mi.Click += (_, _) => _ = EditAsync("assign", item, p.Name);
            menu.Items.Add(mi);
        }
        if (item.For != null && item.PoolPrinters.Count > 0)
        {
            var mi = new MenuItem { Header = $"To any free printer ({string.Join(" or ", item.PoolPrinters)})" };
            mi.Click += (_, _) => _ = EditAsync("assign", item, null);
            menu.Items.Add(mi);
        }
        if (item.Moves.Length > 0)
            menu.Items.Add(new MenuItem { Header = "Toolhead picks are cleared: they were for this printer's spools", IsEnabled = false });
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No other printer", IsEnabled = false });
        menu.IsOpen = true;
    }

    async Task LoadThumbAsync(QueueItem item, Image img)
    {
        var key = item.Folder + "|" + item.Thumb;
        if (!_thumbs.TryGetValue(key, out var src))
        {
            try
            {
                var path = Remote ? await HubClient.PlateThumbAsync(item.Folder, item.Thumb)
                                  : App.Settings.ProjectsFolder is { } root ? System.IO.Path.Combine(root, item.Folder, item.Thumb) : null;
                src = path != null && File.Exists(path) ? await Task.Run(() => LoadImage(path)) : null;
            }
            catch { src = null; }
            _thumbs[key] = src;
        }
        img.Source = src;
    }

    static ImageSource? LoadImage(string path)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            b.DecodePixelWidth = 128;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    // ---- changes -----------------------------------------------------------------------------

    async Task EditAsync(string action, QueueItem item, string? printer = null, DateTime? at = null)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (Remote) { await HubClient.QueueEditAsync(action, item.Folder, item.Plate, printer, at); App.SyncPendingSoon(); }
            else
                switch (action)
                {
                    case "up": App.Runs.MoveInQueue(item.Folder, item.Plate, -1); break;
                    case "down": App.Runs.MoveInQueue(item.Folder, item.Plate, +1); break;
                    case "remove": App.Runs.RemoveFromQueue(item.Folder, item.Plate); break;
                    case "startat": App.Runs.SetStart(item.Folder, item.Plate, at); break;
                    case "assign": App.Runs.Reassign(item.Folder, item.Plate, printer); break;
                }
            ShowError(null);
        }
        catch (Exception e) { ShowError(PlainError.Text(e)); }
        finally { _busy = false; }
        await ReloadAsync();
    }

    async Task StartNowAsync(QueueItem item, PrinterViewModel p)
    {
        if (_busy) return;
        if (Ask.Show(Window.GetWindow(this), $"Start {Title(item)} on {p.Name} now?\n\nMake sure the bed is clear.", "Start now",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _busy = true;
        SummaryText.Text = $"Starting {Title(item)} on {p.Name} (re-slicing first if needed)…";
        Build();
        try
        {
            if (Remote)
            {
                var r = await HubClient.QueueStartAsync(item.Folder, item.Plate, p.Name);
                lock (HubClient.SentByMe) HubClient.SentByMe[p.Name] = r.RemoteFile;
                App.SyncPendingSoon();
            }
            else await App.Runs.StartNowAsync(item.Folder, item.Plate, p, JobOrigins.Server);
            _busy = false;
            if (Window.GetWindow(this) is MainWindow main) main.ScrollTo(p.Name);
            return;
        }
        catch (Exception e) { ShowError($"Couldn't start it: {PlainError.Text(e)}"); }
        finally { _busy = false; }
        await ReloadAsync();
    }

    static string Dur(double s)
    {
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
    }
}
