using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;

namespace ForgeControl;

public partial class MainWindow : Window
{
    /// <summary>Side by side from this width; stacked below it.</summary>
    const double SideBySideWidth = 1100;
    /// <summary>Below this height the side-by-side cards scroll instead of squeezing the camera.</summary>
    const double MinSideBySideHeight = 760;

    /// <summary>The gap between cards: 8 px margin on each side of a card.</summary>
    const double CardGap = 16;
    /// <summary>The narrowest and widest a card can be dragged (narrower cuts off its buttons).</summary>
    public const double MinCardWidth = 330, MaxCardWidth = 1400;

    double _cardWidth;          // the width dragged with a card's grip: 0 until then
    double _shownWidth = 600;   // the width the cards have now (the row can clamp it smaller)

    /// <summary>
    /// The width every printer card gets, and how many fit in a row. <paramref name="wanted"/> is the width picked with
    /// a card's grip, or 0 for as wide as the row gives: two across when the window is wide, one when it isn't.
    /// </summary>
    public static (double Width, int Columns) CardGrid(double available, double wanted, int cards)
    {
        if (available < 200) return (wanted > 0 ? wanted : 600, 1);   // before the window has a size
        if (wanted > 0)
        {
            var width = Math.Min(wanted, available);
            return (width, Math.Max(1, (int)((available + CardGap) / (width + CardGap))));
        }
        var cols = available >= SideBySideWidth ? Math.Min(2, Math.Max(1, cards)) : 1;
        return ((available - CardGap * cols) / cols, cols);
    }

    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly HashSet<PrinterViewModel> _watched = new();


    bool _updating;

    // ---- where the window was --------------------------------------------------------------

    bool _maximized;   // last state that wasn't minimized

    /// <summary>
    /// Back where it was last time (size, position, maximized). With nothing usable saved (first start, or a monitor
    /// that's gone) it opens maximized: the built-in size is bigger than many laptop screens.
    /// </summary>
    void RestorePlacement()
    {
        if (App.Settings.MainWindow is not { Width: >= 200, Height: >= 200 } p) { OpenMaximized("nothing saved"); return; }
        // At least a 100 × 40 piece of its title bar must be on the desktop (a monitor may have been unplugged).
        var desk = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var bar = Rect.Intersect(desk, new Rect(p.Left, p.Top, p.Width, 40));
        if (bar.IsEmpty || bar.Width < 100 || bar.Height < 20) { OpenMaximized($"the saved position ({p.Left:0},{p.Top:0}) isn't on a screen"); return; }
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (p.Left, p.Top, Math.Max(MinWidth, p.Width), Math.Max(MinHeight, p.Height));
        if (p.Maximized) WindowState = WindowState.Maximized;   // maximizes on the monitor it was on
        _maximized = p.Maximized;
    }

    void OpenMaximized(string why)
    {
        Services.Log.Info($"Main window: opening maximized ({why})");
        WindowState = WindowState.Maximized;
        _maximized = true;
    }

    /// <summary>
    /// Once Windows knows the window's screen: its normal (not maximized) size and position fit that screen's work
    /// area, so restoring it never leaves the title bar above the screen or the bottom under the taskbar.
    /// </summary>
    void FitToScreen()
    {
        try
        {
            if (PresentationSource.FromVisual(this) is not { CompositionTarget: { } target }) return;
            var px = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
            var toDip = target.TransformFromDevice;
            var area = new Rect(toDip.Transform(new Point(px.Left, px.Top)), toDip.Transform(new Point(px.Right, px.Bottom)));
            // While maximized, Left/Top/Width/Height are the size it restores to.
            var (w, h) = (Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            var left = Math.Clamp(Left, area.Left, area.Right - w);
            var top = Math.Clamp(Top, area.Top, area.Bottom - h);
            if (w != Width || h != Height || left != Left || top != Top)
            {
                (Left, Top, Width, Height) = (left, top, w, h);
                Services.Log.Info($"Main window: fitted to the screen ({w:0} × {h:0} at {left:0},{top:0})");
            }
        }
        catch { /* placement is a nicety */ }
    }

    /// <summary>Back from minimized the way it was: maximized stays maximized.</summary>
    public void Unminimize() => WindowState = _maximized ? WindowState.Maximized : WindowState.Normal;

    /// <summary>Remembers the window's size, position and maximized state (on hiding to the tray and on exit).</summary>
    public void SavePlacement()
    {
        if (!IsLoaded) return;   // never shown (started in the tray): keep what was saved
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.IsEmpty || r.Width < 200 || r.Height < 200) return;
        App.Settings.MainWindow = new Services.WindowPlacement(r.Left, r.Top, r.Width, r.Height,
            WindowState == WindowState.Maximized || (WindowState == WindowState.Minimized && _maximized));
        App.Settings.Save();
    }

    /// <summary>The Slicer tab's slicer is open with unsaved changes (the installer waits for them).</summary>
    public bool SlicerHasUnsavedWork => Slicer.HasUnsavedWork;

    /// <summary>An update waits for the slicer's unsaved work: show or hide its line in the update bar.</summary>
    public void ShowUpdateWaiting(bool waiting)
    {
        UpdateWaiting.Text = UpdateWait.Line;
        UpdateWaiting.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowUpdate()
    {
        if (_updating) return;
        UpdateButton.Visibility = App.UpdateVersion != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.Content = $"Update to {App.UpdateVersion}";
    }

    /// <summary>A newer version is out (from the server on a client, GitHub otherwise): download it and update in place.</summary>
    async void Update_Click(object sender, RoutedEventArgs e)
    {
        _updating = true;
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Downloading…";
        try
        {
            await App.UpdateAsync(new Progress<double>(p => UpdateButton.Content = $"Downloading… {p:P0}"));
            UpdateButton.Content = "Updating…";   // the update closes this copy and starts the new one
        }
        catch (Exception ex)
        {
            _updating = false;
            UpdateButton.IsEnabled = true;
            ShowUpdate();
            Ask.Show(this, "Couldn't update: " + PlainError.Text(ex), "ForgeControl update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    public MainWindow(ObservableCollection<PrinterViewModel> printers)
    {
        InitializeComponent();
        TopBar.SizeChanged += (_, e) => { if (e.WidthChanged) FitTopBarSoon(); };
        TabsBar.SizeChanged += (_, _) => FitTopBarSoon();
        ActionsBar.SizeChanged += (_, _) => FitTopBarSoon();
        if (SlicerView.SlicerExe != null) SlicerTab.Visibility = Visibility.Visible;   // prototype: only with a slicer set up
        _printers = printers;
        _cardWidth = App.Settings.PrinterCardWidth;
        Look.Changed += LookChanged;
        Closed += (_, _) => Look.Changed -= LookChanged;
        PrinterList.ItemsSource = printers;
        // The cards are made after this: give each one its width as it appears.
        PrinterList.ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (PrinterList.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
                ApplyCardWidth();
        };
        RestorePlacement();
        SourceInitialized += (_, _) => FitToScreen();
        // Waking, unlocking or a display change can leave the window's picture stale too.
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == Microsoft.Win32.PowerModes.Resume) Dispatcher.BeginInvoke(ScheduleRepaint); };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, e) => { if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) Dispatcher.BeginInvoke(ScheduleRepaint); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(ScheduleRepaint);
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) ScheduleRepaint(); };
        // Anything in this window changing size moves what's around it (a dryer line appearing, a temperature getting a
        // digit longer, a tile's text wrapping): repaint the whole window then, not only for the card changes listed in
        // CardShape. Camera pictures keep their size, so video doesn't count.
        EventManager.RegisterClassHandler(typeof(FrameworkElement), SizeChangedEvent, new SizeChangedEventHandler((s, _) =>
        {
            if (_repaintTimer is { IsEnabled: true } || s is not DependencyObject d) return;
            // Changes inside something that keeps its own size move nothing else: the camera's overlays ("LIVE 27 fps")
            // and a progress bar filling up.
            for (var p = d; p != null; p = System.Windows.Media.VisualTreeHelper.GetParent(p))
                if (p is Views.AspectBox or System.Windows.Controls.ProgressBar) return;
            if (Window.GetWindow(d) == this) ScheduleRepaint();
        }));
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) _maximized = WindowState == WindowState.Maximized; };
        Title = App.Settings.ProductTitle;
        App.RoleChanged += () => Title = App.Settings.ProductTitle;
        App.UpdateChanged += () => Dispatcher.BeginInvoke(ShowUpdate);
        ShowUpdate();
        App.QueueChanged += () => Dispatcher.BeginInvoke(ShowQueueCount);
        ShowQueueCount();
        AlertLog.Changed += ShowAlerts;
        ShowAlerts();
        printers.CollectionChanged += (_, _) => OnPrintersChanged();
        // Save bandwidth: stop the in-window cameras while minimised, in the tray or on the Gallery
        // (pop-out camera windows keep theirs).
        StateChanged += (_, _) => UpdateCameraVisibility();
        IsVisibleChanged += (_, _) => UpdateCameraVisibility();
        Claude.CloseRequested += () => ShowClaude(false);
        if (App.Settings.ClaudeOpen) Loaded += (_, _) => ShowClaude(true);
        OnPrintersChanged();
        StartAttention();
    }

    // ---- needs attention: one line above the tabs ------------------------------------------

    readonly DateTime _openedAt = DateTime.Now;
    /// <summary>Printers that have answered since this window opened: only those can be "offline".</summary>
    readonly HashSet<string> _seenOnline = new();
    System.Windows.Threading.DispatcherTimer? _attentionTimer;

    void StartAttention()
    {
        ShowAttention();
        _attentionTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _attentionTimer.Tick += (_, _) => ShowAttention();
        SlicerTab.Checked += (_, _) => ShowAttention();
        SlicerTab.Unchecked += (_, _) => ShowAttention();
        _attentionTimer.Start();
    }

    /// <summary>Looks at what is wrong or waiting, and shows a button for each. Nothing to say: the line goes away.</summary>
    void ShowAttention()
    {
        foreach (var p in _printers.Where(p => p.IsOnline)) _seenOnline.Add(p.Name);
        var items = new List<(string Text, string Go)>();
        var now = DateTime.Now;
        var closed = App.Settings.AttentionClosed ??= new();
        var current = new List<string>();   // everything that is so now, closed or not
        _attentionShown.Clear();
        bool Show(string key)
        {
            current.Add(key);
            if (AttentionDismissals.Hidden(closed, key, now)) return false;
            _attentionShown.Add(key);
            return true;
        }

        var on = App.Settings.Warnings;
        var offline = _printers.Where(p => on.Offline && !p.IsOnline && _seenOnline.Contains(p.Name)
                                           && now - _openedAt > TimeSpan.FromMinutes(2)).Where(p => Show("offline:" + p.Name)).ToList();
        if (offline.Count == 1) items.Add(($"{offline[0].Name} is offline", "printers"));
        else if (offline.Count > 1) items.Add(($"{offline.Count} printers are offline", "printers"));
        var toSave = _printers.Where(p => on.ToSave && p.HasPending).ToList().Count(p => Show("save:" + p.Name));
        if (toSave == 1) items.Add(("A finished print is waiting to be saved", "printers"));
        else if (toSave > 1) items.Add(($"{toSave} finished prints are waiting to be saved", "printers"));
        if (!App.Settings.IsClient)
        {
            var low = App.Spools?.All.Where(s => on.LowSpool && s.Low).ToList().Count(s => Show("spool:" + s.Code)) ?? 0;
            if (low > 0) items.Add(($"{low} spool{(low == 1 ? "" : "s")} running low", "spools"));
            if (on.Care && App.Care?.View(now) is { } care)
                foreach (var c in care)
                {
                    var due = c.Rows.Where(r => r.Due).ToList().Count(r => Show($"care:{c.Name}:{r.Key}"));
                    if (due > 0) items.Add(($"{c.Name}: {due} care job{(due == 1 ? "" : "s")} due", "care"));
                }
            if (on.Backup && BackupRunner.Attention(App.Settings, now) is { } backup && Show(AttentionDismissals.BackupKey(backup))) items.Add((backup, "backup"));
            if (on.Disk && FreeSpace() is { } free and < 5 && Show("disk")) items.Add(($"The Library disk has {free:0.#} GB free", "settings"));
        }

        // Not in the first minutes: the printers and their finished prints are still coming in.
        if (now - _openedAt > TimeSpan.FromMinutes(2) && AttentionDismissals.Prune(closed, current, now)) App.Settings.Save();

        _attention = items;
        AttentionItems.Children.Clear();
        if (on.Bar) foreach (var (text, go) in items) AttentionItems.Children.Add(AttentionButton(text, go));
        // Not over the slicer: it needs the room, and the Printers tab shows the same.
        AttentionBar.Visibility = on.Show && on.Bar && items.Count > 0 && !SlicerShown ? Visibility.Visible : Visibility.Collapsed;
        ShowAlerts();
    }

    /// <summary>What needs attention now, for the Alerts list and its number.</summary>
    List<(string Text, string Go)> _attention = new();

    /// <summary>A warning as a line to click: it goes where the thing is put right.</summary>
    Button AttentionButton(string text, string go)
    {
        var button = new Button
        {
            Content = text, Style = (Style)FindResource("WordButton"), Margin = new Thickness(0, 0, 26, 0), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = go switch
            {
                "spools" => "Open the Spools tab",
                "care" => "Open Printer care in the Stats tab",
                "backup" or "settings" => "Open Settings",
                _ => "Show the printers",
            },
        };
        button.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        button.Click += (_, _) =>
        {
            AlertsPopup.IsOpen = false;
            if (go == "spools") SpoolsTab.IsChecked = true;
            else if (go == "care") { StatsTab.IsChecked = true; Stats.ShowCare(); }
            else if (go is "backup" or "settings") SettingsRequested?.Invoke();
            else ShowPrinters();
        };
        return button;
    }

    /// <summary>Light or dark was switched while the window is open: what code drew in the old colors is drawn again.</summary>
    void LookChanged()
    {
        foreach (var p in _printers) p.LookChanged();
        Stats.Repaint();
        SpoolList.Repaint();
        Queue.Repaint();
        Tools.Reload();
        ShowAttention();
    }

    /// <summary>The warnings picked in Settings changed.</summary>
    public void WarningsChanged() => ShowAttention();

    /// <summary>A care job was marked done: its item leaves the bar straight away.</summary>
    public void CareChanged() => ShowAttention();

    /// <summary>The items on the bar now, by key.</summary>
    readonly List<string> _attentionShown = new();

    void AttentionClose_Click(object sender, RoutedEventArgs e)
    {
        foreach (var key in _attentionShown) App.Settings.AttentionClosed[key] = DateTime.Now;
        App.Settings.Save();
        ShowAttention();
    }

    /// <summary>GB free on the Library's drive, or null when it can't be asked (a network folder).</summary>
    static double? FreeSpace()
    {
        try
        {
            if (App.Settings.ProjectsFolder is not { Length: > 0 } root) return null;
            if (!Directory.Exists(root)) return null;
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace / (double)(1L << 30);
        }
        catch { return null; }
    }

    public event Action? SettingsRequested;

    // ---- Claude panel ----------------------------------------------------------------------

    void ClaudeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) ShowClaude(ClaudeToggle.IsChecked == true);
    }

    public void ShowClaude(bool show)
    {
        if (ClaudeToggle.IsChecked != show) { ClaudeToggle.IsChecked = show; return; }   // comes back here via Checked/Unchecked
        if (show && WizardShown) { _wizardBehind = true; Wizard.Visibility = Visibility.Collapsed; }
        Claude.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        // Claude was asked from the wizard: closing Claude brings the wizard back, as it was.
        if (!show && _wizardBehind) { _wizardBehind = false; Wizard.Visibility = Visibility.Visible; }
        LayoutSidePanes();
        if (App.Settings.ClaudeOpen != show) { App.Settings.ClaudeOpen = show; App.Settings.Save(); }
        if (show) Claude.FocusInput();
        Dispatcher.BeginInvoke(Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---- calibration wizard pane ---------------------------------------------------------------

    bool ClaudeShown => Claude.Visibility == Visibility.Visible;
    bool WizardShown => Wizard.Visibility == Visibility.Visible;
    bool _wizardBehind;   // Claude took the column from the wizard: giving it back when Claude closes

    /// <summary>
    /// The right column holds the Claude panel or the calibration wizard, never both: one splitter and one width, and
    /// each pane keeps its own width.
    /// </summary>
    void LayoutSidePanes()
    {
        var shown = ClaudeShown || WizardShown;
        var min = ClaudeShown ? 320 : WizardShown ? WizardMinWidth : 0;
        var width = ClaudeShown ? App.Settings.ClaudeWidth : App.Settings.WizardWidth;
        Splitter.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        SplitterColumn.Width = new GridLength(shown ? 8 : 0);
        ClaudeColumn.Width = new GridLength(shown ? Math.Clamp(width, min, 1200) : 0);
        ClaudeColumn.MinWidth = min;
    }

    /// <summary>Narrowest the wizard pane gets (its footer buttons wrap below this).</summary>
    const double WizardMinWidth = 380;

    /// <summary>Shows the calibration wizard in the right column, or closes it (the Claude panel takes its place).</summary>
    public void ShowWizard(bool show)
    {
        // One pane at a time: the toggle's handler does the hiding and the width, as when Claude is closed by hand.
        if (show && ClaudeShown) ClaudeToggle.IsChecked = false;
        Wizard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) _wizardBehind = false;
        LayoutSidePanes();
        if (!show) Wizard.Leave();
        Dispatcher.BeginInvoke(Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Opens the calibration wizard in the right pane, for this printer and toolhead when given.</summary>
    public void OpenWizard(PrinterViewModel? printer = null, int? head = null, bool printerMode = false)
    {
        ShowWizardBesideSlicer();     // the slicer's tests are set up in the Slicer tab, which stays on the left
        Wizard.Prepare(printer, head, printerMode);
    }

    /// <summary>Opens the calibration wizard on a test made earlier (Tools → Test prints).</summary>
    public void OpenWizard(CalibrationJob job)
    {
        ShowWizardBesideSlicer();
        Wizard.Prepare(job);
    }

    /// <summary>
    /// The pane first, then the Slicer tab: the slicer's window then appears at its final width. Shown the other way
    /// round it covered the pane's place for a moment, and Windows could leave that part of the screen white.
    /// </summary>
    void ShowWizardBesideSlicer()
    {
        ShowWizard(true);
        if (IsVisible) { UpdateLayout(); Slicer.PlaceWhileHidden(); }
        TryShowSlicer();
        ScheduleRepaint();
    }

    public void CloseWizard() => ShowWizard(false);

    void Splitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (WizardShown) App.Settings.WizardWidth = ClaudeColumn.ActualWidth;
        else App.Settings.ClaudeWidth = ClaudeColumn.ActualWidth;
        App.Settings.Save();
        Relayout();
    }

    public void ShutdownClaude() => Claude.Shutdown();

    /// <summary>Opens the Claude panel and asks it something on another window's behalf (see ClaudePanel.Ask).</summary>
    public bool AskClaude(string shown, string prompt)
    {
        ShowClaude(true);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        return Claude.Ask(shown, prompt);
    }

    void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    void Help_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).OpenHelp();

    // ---- alerts: the bell between Claude and ? --------------------------------------------------

    static System.Windows.Media.Brush AlertRed => (System.Windows.Media.Brush)Application.Current.FindResource("LookBadBrush");

    /// <summary>A number while something is new or needs you, in red when a printer has trouble; just the word otherwise.</summary>
    void ShowAlerts()
    {
        AlertsButton.Visibility = App.Settings.Warnings.Show ? Visibility.Visible : Visibility.Collapsed;
        if (!App.Settings.Warnings.Show) AlertsPopup.IsOpen = false;
        var unseen = AlertLog.Unseen;
        var warnings = App.Settings.Warnings.Bar ? 0 : _attention.Count;
        var n = unseen + warnings;
        AlertsBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        AlertsCount.Text = n > 9 ? "9+" : n.ToString();
        AlertsBadge.SetResourceReference(Border.BackgroundProperty, AlertLog.Items.Take(unseen).Any(a => Bad(a.Kind)) ? "LookBadBrush" : "AccentFillColorDefaultBrush");
        AlertsButton.ToolTip = n == 0 ? "Alerts" : string.Join(", ", new[]
        {
            unseen > 0 ? $"{unseen} new alert{(unseen == 1 ? "" : "s")}" : "", warnings > 0 ? $"{warnings} thing{(warnings == 1 ? "" : "s")} to look at" : "",
        }.Where(x => x.Length > 0));
        if (AlertsPopup.IsOpen) FillAlerts();
    }

    static bool Bad(AlertKind k) => k is AlertKind.Failed or AlertKind.Problem or AlertKind.Offline or AlertKind.Paused;

    void Alerts_Click(object sender, RoutedEventArgs e)
    {
        FillAlerts();
        AlertsPopup.IsOpen = true;
        AlertLog.MarkSeen();
    }

    void AlertsClear_Click(object sender, RoutedEventArgs e) => AlertLog.Clear();

    void FillAlerts()
    {
        AlertsList.Children.Clear();
        if (_attention.Count > 0 && !App.Settings.Warnings.Bar)
        {
            var box = new StackPanel { Margin = new Thickness(14, 0, 14, 10) };
            foreach (var (text, go) in _attention) box.Children.Add(AttentionButton(text, go));
            var hide = new Button { Content = "Hide these", Style = (Style)FindResource("WordButton"), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                                    ToolTip = "They come back if they happen again. Pick which ones you get in Settings, Notifications." };
            hide.Click += AttentionClose_Click;
            box.Children.Add(hide);
            AlertsList.Children.Add(box);
        }
        AlertsClearButton.Visibility = AlertLog.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (AlertLog.Items.Count == 0)
        {
            AlertsList.Children.Add(new TextBlock
            {
                Text = "No alerts lately. When a print finishes, fails or needs you, it's listed here.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 4, 14, 6), Style = (Style)FindResource("Caption"),
            });
            return;
        }
        var unseen = AlertLog.Unseen;
        for (var i = 0; i < AlertLog.Items.Count; i++)
        {
            var a = AlertLog.Items[i];
            var bad = Bad(a.Kind);
            var row = new DockPanel { Margin = new Thickness(0) };
            // New ones get a coloured bar on the left; problems in red.
            row.Children.Add(new Border
            {
                Width = 3, Margin = new Thickness(0, 2, 10, 2),
                Background = i < unseen ? (bad ? AlertRed : (System.Windows.Media.Brush)FindResource("AccentFillColorDefaultBrush"))
                                        : System.Windows.Media.Brushes.Transparent,
            });
            DockPanel.SetDock(row.Children[0], Dock.Left);
            if (a.Snapshot is { } path && System.IO.File.Exists(path))
            {
                var img = new System.Windows.Media.Imaging.BitmapImage();
                try
                {
                    img.BeginInit(); img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    img.UriSource = new Uri(path); img.DecodePixelWidth = 160; img.EndInit(); img.Freeze();
                    var pic = new Border { Width = 80, Height = 45, CornerRadius = new CornerRadius(2), Margin = new Thickness(8, 2, 0, 2),
                                           Background = System.Windows.Media.Brushes.Black, ClipToBounds = true,
                                           Child = new Image { Source = img, Stretch = System.Windows.Media.Stretch.UniformToFill } };
                    DockPanel.SetDock(pic, Dock.Right);
                    row.Children.Add(pic);
                }
                catch { /* no picture */ }
            }
            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = a.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Foreground = bad ? AlertRed : (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush"),
            });
            if (a.Body.Length > 0) text.Children.Add(new TextBlock { Text = a.Body, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush"), Margin = new Thickness(0, 1, 0, 0) });
            text.Children.Add(new TextBlock { Text = $"{a.Printer}, {When(a.At)}", Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(text);

            var item = new Button
            {
                Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(4, 8, 14, 8), Margin = new Thickness(4, 0, 4, 2), Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0), ToolTip = "Open this printer",
            };
            var printer = a.Printer;
            item.Click += (_, _) => { AlertsPopup.IsOpen = false; AlertLog.Activate?.Invoke(printer, "open"); };
            AlertsList.Children.Add(item);
        }
    }

    static string When(DateTime t) =>
        t.Date == DateTime.Today ? t.ToString("h:mm tt")
        : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday " + t.ToString("h:mm tt")
        : t.ToString("ddd h:mm tt");

    // ---- rearranging: drag a printer's tile onto another's spot ----------------------------------------

    Point? _dragFrom;
    PrinterCard? _dragCard;

    static T? Up<T>(object? o) where T : DependencyObject
    {
        for (var d = o as DependencyObject; d != null;
             d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T t) return t;
        return null;
    }

    void PrinterList_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Not from a control that uses the mouse itself (buttons, sliders, boxes, scroll bars).
        var src = e.OriginalSource;
        var busy = Up<System.Windows.Controls.Primitives.ButtonBase>(src) != null || Up<System.Windows.Controls.Primitives.RangeBase>(src) != null
                   || Up<System.Windows.Controls.Primitives.TextBoxBase>(src) != null || Up<ComboBox>(src) != null
                   || Up<System.Windows.Controls.Primitives.Thumb>(src) != null;
        _dragCard = busy ? null : Up<PrinterCard>(src);
        _dragFrom = _dragCard != null ? e.GetPosition(PrinterList) : null;
    }

    void PrinterList_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragFrom is not { } from || _dragCard is not { DataContext: PrinterViewModel vm } card || _printers.Count < 2) return;
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) { _dragFrom = null; return; }
        var d = e.GetPosition(PrinterList) - from;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance * 3 && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 3) return;
        _dragFrom = null;
        card.Opacity = 0.5;
        try { DragDrop.DoDragDrop(card, new DataObject(typeof(PrinterViewModel), vm), DragDropEffects.Move); }
        finally { card.Opacity = 1; _dragCard = null; }
    }

    void PrinterList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(PrinterViewModel)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void PrinterList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(PrinterViewModel)) is not PrinterViewModel vm) return;
        // Dropped on another tile: it takes that tile's place. Past the last one: to the end.
        var to = Up<PrinterCard>(e.OriginalSource)?.DataContext is PrinterViewModel target ? _printers.IndexOf(target) : _printers.Count - 1;
        ((App)Application.Current).MovePrinter(vm, to);
        e.Handled = true;
    }

    void AddPrinter_Click(object sender, RoutedEventArgs e)
    {
        if (SetupWindow.EditPrinters(this) is { } list) ((App)Application.Current).ApplyPrinters(list);
    }

    void OnPrintersChanged()
    {
        foreach (var p in _watched.Where(p => !_printers.Contains(p)).ToList())
        {
            p.Changed -= UpdateSummary;
            p.PropertyChanged -= CardShapeMayChange;
            _watched.Remove(p);
        }
        foreach (var p in _printers.Where(p => _watched.Add(p)))
        {
            p.Changed += UpdateSummary;
            p.PropertyChanged += CardShapeMayChange;
        }
        NoPrinters.Visibility = _printers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Relayout();
        UpdateSummary();
        UpdateCameraVisibility();
    }

    bool GalleryShown => GalleryTab.IsChecked == true;
    bool StatsShown => StatsTab.IsChecked == true;
    bool QueueShown => QueueTab.IsChecked == true;
    bool ToolsShown => ToolsTab.IsChecked == true;
    bool SpoolsShown => SpoolsTab.IsChecked == true;
    bool SlicerShown => SlicerTab.IsChecked == true;

    void View_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || Gallery == null || Stats == null || Queue == null || Tools == null || SpoolList == null || Slicer == null) return;
        Scroller.Visibility = GalleryShown || StatsShown || QueueShown || ToolsShown || SpoolsShown || SlicerShown ? Visibility.Collapsed : Visibility.Visible;
        Slicer.Visibility = SlicerShown ? Visibility.Visible : Visibility.Hidden;
        if (SlicerShown) Slicer.Shown();
        SpoolList.Visibility = SpoolsShown ? Visibility.Visible : Visibility.Collapsed;
        if (SpoolsShown) SpoolList.Reload();
        Gallery.Visibility = GalleryShown ? Visibility.Visible : Visibility.Collapsed;
        Stats.Visibility = StatsShown ? Visibility.Visible : Visibility.Collapsed;
        Queue.Visibility = QueueShown ? Visibility.Visible : Visibility.Collapsed;
        Tools.Visibility = ToolsShown ? Visibility.Visible : Visibility.Collapsed;
        if (GalleryShown) Gallery.Reload();
        if (StatsShown) Stats.Reload();
        if (ToolsShown) Tools.Reload();
        Queue.SetShown(QueueShown);
        UpdateCameraVisibility();
    }

    /// <summary>Where the Gallery comes from changed (hub / client): reload it if it's on screen.</summary>
    public void RefreshGalleryIfShown()
    {
        if (GalleryShown) Gallery.Reload();
    }

    /// <summary>A project was added or changed: show it in the Gallery.</summary>
    public void RefreshGallery()
    {
        GalleryTab.IsChecked = true;
        Gallery.Reload();
    }

    /// <summary>Switch to the Printers view (e.g. after starting a print from the Gallery).</summary>
    public void ShowPrinters() => PrintersTab.IsChecked = true;

    /// <summary>Switch to the Queue view (a printer card's Queue button).</summary>
    public void ShowQueue()
    {
        if (WindowState == WindowState.Minimized) Unminimize();
        QueueTab.IsChecked = true;
    }

    void ShowQueueCount()
    {
        var n = App.QueueCount;
        QueueCountText.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueCountText.Text = n.ToString();
        System.Windows.Automation.AutomationProperties.SetName(QueueTab, n > 0 ? $"Queue view, {n} waiting" : "Queue view");
    }

    // ---- the top bar in a narrow window --------------------------------------------------------

    bool _barQueued;

    void FitTopBarSoon()
    {
        if (_barQueued) return;
        _barQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, FitTopBar);
    }

    /// <summary>Tabs and words in one row; tighter when that is too wide; else the words get their own row under the tabs.</summary>
    void FitTopBar()
    {
        _barQueued = false;
        var room = TopBar.ActualWidth;
        if (room <= 0) return;
        var tabs = TabsBar.Children.OfType<RadioButton>().ToList();
        var shown = tabs.Count(x => x.Visibility == Visibility.Visible);
        var gap = tabs[0].Margin.Right;
        var bare = BarFit.Width(TabsBar) + BarFit.Width(ActionsBar) + 20 - gap * shown;
        var want = bare + 30 * shown <= room ? 30 : bare + 16 * shown <= room ? 16 : 22;
        if (gap != want) foreach (var x in tabs) x.Margin = new Thickness(0, 0, want, 0);
        var below = bare + want * shown > room;
        DockPanel.SetDock(ActionsBar, below ? Dock.Bottom : Dock.Right);
        ActionsBar.Margin = below ? new Thickness(0, 2, 0, 8) : default;
    }

    void UpdateCameraVisibility()
    {
        // Only the Printers tab shows cameras: on any other their video isn't decoded (a pop-out keeps its own going).
        var visible = IsVisible && WindowState != WindowState.Minimized
                      && !GalleryShown && !StatsShown && !QueueShown && !ToolsShown && !SpoolsShown && !SlicerShown;
        foreach (var p in _printers) p.SetMainVisible(visible);
    }

    /// <summary>Bring a printer's card into view (used when a notification is clicked).</summary>
    public void ScrollTo(string printerName)
    {
        ShowPrinters();
        var vm = _printers.FirstOrDefault(p => p.Name == printerName);
        if (vm == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (PrinterList.ItemContainerGenerator.ContainerFromItem(vm) is FrameworkElement card)
                card.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) => Relayout();

    // ---- full repaints -------------------------------------------------------------------------

    /// <summary>Changes that move things around on a printer card (a print starting or ending, a banner, the move queue).</summary>
    static readonly HashSet<string> CardShape = new()
    {
        nameof(PrinterViewModel.StatusText), nameof(PrinterViewModel.HasJob), nameof(PrinterViewModel.IsOnline),
        nameof(PrinterViewModel.ErrorText), nameof(PrinterViewModel.MovesText), nameof(PrinterViewModel.HasPending),
        nameof(PrinterViewModel.HasNextUp), nameof(PrinterViewModel.HasExtraSlots), nameof(PrinterViewModel.EjectNote),
    };

    System.Windows.Threading.DispatcherTimer? _repaintTimer;
    int _repaintsLeft;

    void CardShapeMayChange(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != null && CardShape.Contains(e.PropertyName)) ScheduleRepaint();
    }

    /// <summary>
    /// On this laptop (AMD + NVIDIA graphics) Windows sometimes doesn't show parts of the window that changed when a
    /// card's layout moved: a finished print kept showing "Printing 93%" on top of its new layout until the window was
    /// minimized. The window's contents were right; only the picture on screen was stale. So after such a change, after
    /// anything in the window changes size, and after waking or a display change, the whole window is repainted (twice:
    /// once settled, once a bit later).
    /// </summary>
    void ScheduleRepaint()
    {
        _repaintsLeft = 2;
        // Already waiting: that repaint covers this change too. (Restarting the wait each time would put it off for as
        // long as things keep changing, e.g. temperatures while heating.)
        if (_repaintTimer is { IsEnabled: true }) return;
        if (_repaintTimer == null)
        {
            _repaintTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _repaintTimer.Tick += (_, _) =>
            {
                RepaintAll();
                _repaintTimer!.Interval = TimeSpan.FromMilliseconds(1500);
                if (--_repaintsLeft <= 0) { _repaintTimer.Stop(); _repaintTimer.Interval = TimeSpan.FromMilliseconds(500); }
            };
        }
        _repaintTimer.Stop();
        _repaintTimer.Start();
    }

    /// <summary>Opens a file in the Slicer tab and shows it. False when there's no Slicer tab (open the slicer instead).</summary>
    public bool OpenInSlicer(string file)
    {
        if (SlicerView.SlicerExe == null) return false;
        Slicer.Open(file);          // before showing the tab, so a slicer that isn't running yet starts with the file
        SlicerTab.IsChecked = true;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        return true;
    }

    /// <summary>From any window: <see cref="OpenInSlicer"/> on the main window.</summary>
    public static bool TryOpenInSlicer(string file) => Application.Current?.MainWindow is MainWindow m && m.OpenInSlicer(file);

    /// <summary>
    /// Shows the Slicer tab, starting its slicer if it isn't running (Claude designing a part in its Design tab).
    /// False when there's no Slicer tab.
    /// </summary>
    public static bool TryShowSlicer()
    {
        if (SlicerView.SlicerExe == null || Application.Current?.MainWindow is not MainWindow m) return false;
        m.SlicerTab.IsChecked = true;
        if (!m.IsVisible) m.Show();
        if (m.WindowState == WindowState.Minimized) m.WindowState = WindowState.Normal;
        return true;
    }

    /// <summary>
    /// Closing ForgeControl: if the Slicer tab's slicer is open, show it and ask it to close first (it asks about
    /// unsaved changes); <paramref name="then"/> runs once it has. False when there's nothing to wait for.
    /// </summary>
    public void ShowSlicerTab() => SlicerTab.IsChecked = true;

    /// <summary>The Slicer tab, when there is one (the calibration wizard asks its slicer for tests).</summary>
    public static Views.SlicerView? SlicerTabView =>
        SlicerView.SlicerExe != null && Application.Current?.MainWindow is MainWindow m ? m.Slicer : null;

    public bool CloseSlicerFirst(Action then)
    {
        if (!Slicer.CloseFirst(then)) return false;
        SlicerTab.IsChecked = true;
        return true;
    }

    /// <summary>An update or uninstall is closing this copy: the slicer must not hold it up with a question.</summary>
    public bool CloseSlicerForInstaller(Action then) => Slicer.CloseForInstaller(then);

    void RepaintAll()
    {
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // The window itself, then each child window but the slicer's: erasing that one blanks the whole slicer for a
        // moment (it repaints itself fine). NOCHILDREN: without it Windows also waits for the slicer to repaint, and
        // while that was busy (loading a model) every printer status change froze ForgeControl until it was done.
        RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_NOCHILDREN | RDW_UPDATENOW);
        var slicer = Slicer.Container;
        for (var child = GetWindow(hwnd, GW_CHILD); child != IntPtr.Zero; child = GetWindow(child, GW_HWNDNEXT))
            if (child != slicer)
                RedrawWindow(child, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW);
        // Beside the slicer, asking Windows isn't enough: the pane could stay white until another tab was opened. A
        // change WPF has to draw (too faint to see, behind everything in the pane) puts the whole pane up again.
        if (SlicerShown && (ClaudeShown || WizardShown))
            SidePane.Background = ReferenceEquals(SidePane.Background, FaintBrush) ? System.Windows.Media.Brushes.Transparent : FaintBrush;
    }

    static readonly System.Windows.Media.Brush FaintBrush = Faint();

    static System.Windows.Media.Brush Faint()
    {
        var b = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 128, 128, 128));
        b.Freeze();
        return b;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    const uint RDW_INVALIDATE = 0x1, RDW_ERASE = 0x4, RDW_NOCHILDREN = 0x40, RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100, RDW_FRAME = 0x400;
    const uint GW_HWNDNEXT = 2, GW_CHILD = 5;

    void Relayout()
    {
        var m = PrinterList.Margin;
        var available = Scroller.ActualWidth - m.Left - m.Right;
        var (width, cols) = CardGrid(available, _cardWidth, _printers.Count);
        _shownWidth = width;
        ApplyCardWidth();

        // Cards are only as tall as their content. With one row of printers side by side they may not be
        // taller than the window either (the camera shrinks to fit), down to a sensible minimum, below
        // which the window scrolls. More printers than fit in one row, or stacked: full size, scroll.
        // Extra window height is never stretched into the cards (that left a gap under the camera).
        PrinterList.Height = double.NaN;
        PrinterList.MaxHeight = cols > 1 && _printers.Count <= cols
            ? Math.Max(Scroller.ActualHeight - m.Top - m.Bottom, MinSideBySideHeight)
            : double.PositiveInfinity;
    }

    /// <summary>Gives every card the width the row has for it: the one you dragged, or the row's own.</summary>
    void ApplyCardWidth()
    {
        for (var i = 0; i < PrinterList.Items.Count; i++)
            if (PrinterList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement c) c.Width = _shownWidth;
    }

    // ---- narrower or wider cards: a card's right side or bottom-right corner is dragged ------------------

    double _resizeX;       // where the pointer was when the grip was pressed (window coordinates)
    double _resizeFrom;    // and the card width then
    int _resizeInRow = 1;  // which card in its row was dragged: 1 for the first

    /// <summary>
    /// The card width while a grip is dragged: the width when it was pressed, plus how far the pointer has moved.
    /// Not the sum of the thumb's own movements: widening the card moves its grip, so a card further along a row
    /// would report its own movement as drag as well, and the width would run away and jitter. Every card takes the
    /// new width, so the second card's grip travels twice as far as the first: dividing by the position in the row
    /// keeps the dragged grip under the pointer.
    /// </summary>
    public static double ResizedWidth(double from, double startX, double x, int inRow = 1) =>
        Math.Clamp(from + (x - startX) / Math.Max(1, inRow), MinCardWidth, MaxCardWidth);

    /// <summary>A card's grip was pressed: resize from the width the cards have now, and from this pointer place.</summary>
    public void StartCardResize(double x, object? printer = null)
    {
        _resizeX = x;
        _resizeFrom = _shownWidth;
        _cardWidth = _shownWidth;
        var perRow = Math.Max(1, (int)((Scroller.ActualWidth + CardGap) / (_shownWidth + CardGap)));
        var index = printer == null ? 0 : PrinterList.Items.IndexOf(printer);
        _resizeInRow = index < 0 ? 1 : index % perRow + 1;
    }

    /// <summary>The pointer moved while the grip is held: every card takes the new width, and as many as fit share a row.</summary>
    public void ResizeCards(double x)
    {
        if (_cardWidth <= 0) return;
        _cardWidth = ResizedWidth(_resizeFrom, _resizeX, x, _resizeInRow);
        Relayout();
    }

    /// <summary>The card size was picked in ⚙ Settings: take it, and lay the cards out again.</summary>
    public void CardsChanged()
    {
        _cardWidth = App.Settings.PrinterCardWidth;
        Relayout();
    }

    /// <summary>For --selfcheck: open every tab once, so each view is built (the Slicer tab is left alone: it starts a slicer).</summary>
    public void SelfCheckTabs()
    {
        foreach (var tab in new[] { GalleryTab, StatsTab, QueueTab, ToolsTab, SpoolsTab })
        {
            tab.IsChecked = true;
            UpdateLayout();
        }
        PrintersTab.IsChecked = true;
        UpdateLayout();
        // The calibration wizard pane: built and laid out in the right column beside the Slicer tab, then closed.
        ShowWizard(true);
        UpdateLayout();
        ShowWizard(false);
        UpdateLayout();
        if (FeatureSwitch.MakeSomething)
        {
            // The window that lists the makes, with its pictures: built, laid out and closed.
            var make = new MakeWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            make.Width = make.MinWidth;      // at its smallest size, to be sure the headings and cards fit and scroll
            make.Height = make.MinHeight;
            make.Show();
            make.UpdateLayout();
            make.Close();
        }
        // The generator windows that are offered: built, laid out and closed (no photo or model is loaded).
        foreach (var kind in FeatureSwitch.MakeSomething
                     ? new[] { GeneratorKind.Swatch, GeneratorKind.Lithophane, GeneratorKind.Words, GeneratorKind.Keyring, GeneratorKind.CookieCutter,
                             GeneratorKind.Gridfinity, GeneratorKind.Drawer, GeneratorKind.QrSign, GeneratorKind.Map,
              GeneratorKind.Spool, GeneratorKind.Fasteners, GeneratorKind.Jar, GeneratorKind.Gear, GeneratorKind.Puzzle, GeneratorKind.Painting, GeneratorKind.Handle,
                             GeneratorKind.ColorLithophane, GeneratorKind.ColorPhoto, GeneratorKind.NamePlate, GeneratorKind.Box, GeneratorKind.Logo,
                             GeneratorKind.NameSign, GeneratorKind.ToolTray, GeneratorKind.Vase, GeneratorKind.Hook,
                             GeneratorKind.PhotoWall, GeneratorKind.Clicker, GeneratorKind.Ornament, GeneratorKind.Bearing, GeneratorKind.PhoneStand, GeneratorKind.Bricks, GeneratorKind.Mouthpiece, GeneratorKind.ShelfLegs, GeneratorKind.ColorCard }
                     : new[] { GeneratorKind.Swatch })
        {
            var g = new GeneratorWindow(kind)
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
            };
            g.Show();
            g.UpdateLayout();
            g.Close();
        }
    }

    /// <summary>The grip was let go: keep the width for next time.</summary>
    public void FinishCardResize()
    {
        if (_cardWidth <= 0) return;
        App.Settings.PrinterCardWidth = _cardWidth;
        App.Settings.Save();
        Log.Info($"Printer cards: {_cardWidth:0} wide, {Math.Max(1, (int)((Scroller.ActualWidth + CardGap) / (_shownWidth + CardGap)))} per row");
    }

    void UpdateSummary()
    {
        var online = _printers.Count(p => p.IsOnline);
        var printing = _printers.Count(p => p.JobState is "printing");
        var paused = _printers.Count(p => p.JobState is "paused");
        var parts = new List<string> { $"{online} of {_printers.Count} online" };
        if (printing > 0) parts.Add($"{printing} printing");
        if (paused > 0) parts.Add($"{paused} paused");
        PrintersTab.ToolTip = _printers.Count == 0 ? "Printers" : string.Join(", ", parts);
    }
}
