using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

public partial class SettingsWindow : Window
{
    static SettingsWindow? _open;
    readonly AppSettings _settings;
    readonly Notifier _notifier;
    /// <summary>True while the window fills its boxes: their change events then save nothing.</summary>
    bool _filling = true;

    public static void Open(Window owner, AppSettings settings, IReadOnlyList<PrinterViewModel> printers, Notifier notifier)
    {
        if (_open != null) { _open.Activate(); return; }
        _open = new SettingsWindow(settings, printers, notifier) { Owner = owner };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    SettingsWindow(AppSettings settings, IReadOnlyList<PrinterViewModel> printers, Notifier notifier)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _settings = settings;
        _notifier = notifier;
        BuildPages();

        var times = Enumerable.Range(0, 48).Select(i => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(30 * i)).ToString("HH:mm")).ToList();
        QuietStartBox.ItemsSource = times;
        QuietEndBox.ItemsSource = times;
        DataContext = settings.Notifications;
        WarningsPanel.DataContext = settings.Warnings;
        (settings.Warnings.Bar ? WarnBarBox : WarnCountBox).IsChecked = true;
        (settings.Look switch { Look.Dark => LookDark, Look.Light => LookLight, _ => LookSystem }).IsChecked = true;

        CloseToTrayBox.IsChecked = settings.CloseToTray;
        TrashPhotosBox.IsChecked = settings.TrashPhotosAfterSuccess;
        WebRtcBox.IsChecked = settings.CameraWebRtc;
        var sizes = CardSizeBox.Items.OfType<ComboBoxItem>().ToList();
        var shown = CardSizeShown(settings.PrinterCardWidth, sizes.Select(i => (string)i.Tag));
        if (shown == OwnCardSize) CardSizeBox.Items.Add(new ComboBoxItem { Content = "Your own size (dragged)", Tag = OwnCardSize });
        CardSizeBox.SelectedItem = CardSizeBox.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == shown);
        _cardSizeOpened = shown;
        ClaudeModelBox.ItemsSource = new Dictionary<string, string>
        {
            ["opus"] = "Opus: most capable",
            ["sonnet"] = "Sonnet: quicker",
            ["haiku"] = "Haiku: quickest, for simple questions",
        };
        ClaudeModelBox.SelectedValue = settings.ClaudeModel is "sonnet" or "haiku" ? settings.ClaudeModel : "opus";
        ClaudeEffortBox.ItemsSource = new Dictionary<string, string>
        {
            ["medium"] = "Normal",
            ["high"] = "Thorough (recommended)",
            ["xhigh"] = "Extra thorough: slower",
            ["max"] = "Maximum: slowest",
        };
        ClaudeEffortBox.SelectedValue = settings.ClaudeEffort is "medium" or "xhigh" or "max" ? settings.ClaudeEffort : "high";
        WatchDownloadsBox.IsChecked = settings.WatchDownloads;
        ClaudeAutoBox.IsChecked = !settings.ClaudeAskAll;
        ClaudeAskAllBox.IsChecked = settings.ClaudeAskAll;
        ShowFolders();
        StartupBox.IsChecked = StartupRegistration.IsEnabled;
        TestPrinterBox.ItemsSource = printers;
        TestPrinterBox.SelectedItem = printers.FirstOrDefault(p => p.IsOnline) ?? printers.FirstOrDefault();

        ShowRole();
        ShowPhone();
        var copyNote = Installer.OwnsShell && Installer.IsInstalled ? "" : Installer.IsInstalled ? "  (not the installed copy)" : "";
        VersionText.Text = $"ForgeControl {Installer.Version}{copyNote}";
        var feedOn = UpdateFeed.Enabled;
        UpdatesBox.IsChecked = feedOn;
        ShowUpdates();
        _printers = printers;
        ShowDiagnostics();
        var diagTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        diagTimer.Tick += (_, _) => ShowDiagnostics();
        diagTimer.Start();
        Closed += (_, _) => diagTimer.Stop();
        App.RoleChanged += ShowRole;
        App.RoleChanged += ShowUpdates;
        UpdateFeed.Checked += ShowUpdates;
        void OnUpdateChanged() => Dispatcher.BeginInvoke(ShowUpdates);   // an update found while Settings is open
        App.UpdateChanged += OnUpdateChanged;
        Activated += (_, _) => ShowRole();   // e.g. a PC was paired in the Hub window
        Closed += (_, _) => { App.RoleChanged -= ShowRole; App.RoleChanged -= ShowUpdates; UpdateFeed.Checked -= ShowUpdates; App.UpdateChanged -= OnUpdateChanged; Apply(); };
    }

    // ---- the look, and what counts as a warning ------------------------------------------------

    void Look_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string mode }) return;
        _settings.Look = mode;
        _settings.Save();
        Look.Apply(mode);
    }

    void Warning_Click(object sender, RoutedEventArgs e) => WarningsPicked();

    void WarningsOff_Click(object sender, RoutedEventArgs e)
    {
        _settings.Warnings.AllOff();
        WarningsPanel.DataContext = null;   // plain settings: they don't say when they change
        WarningsPanel.DataContext = _settings.Warnings;
        WarningsPicked();
    }

    void CardsOff_Click(object sender, RoutedEventArgs e)
    {
        _settings.Notifications.AllOff();
        CardsPanel.DataContext = null;   // drawn again, as above
        CardsPanel.DataContext = _settings.Notifications;
        _settings.Save();
    }

    void WarnShow_Click(object sender, RoutedEventArgs e) { _settings.Warnings.Bar = WarnBarBox.IsChecked == true; WarningsPicked(); }

    void WarningsPicked()
    {
        _settings.Save();
        (Application.Current.MainWindow as MainWindow)?.WarningsChanged();
    }

    // ---- the printer cards' size ---------------------------------------------------------------

    internal const string OwnCardSize = "own";
    readonly string _cardSizeOpened;

    /// <summary>The Size choice for a card width: one of the listed sizes, or "own" for a width that was dragged.</summary>
    internal static string CardSizeShown(double width, IEnumerable<string> sizes)
    {
        foreach (var s in sizes)
            if (double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var w) && Math.Abs(w - width) < 0.01) return s;
        return OwnCardSize;
    }

    /// <summary>The width to keep when Settings closes: the size picked here, or what the cards have now if none was.</summary>
    internal static double CardWidthAfter(string? picked, string opened, double now) =>
        picked != opened && double.TryParse(picked, System.Globalization.CultureInfo.InvariantCulture, out var w) ? w : now;

    // ---- pages -------------------------------------------------------------------------------

    sealed record PageItem(string Title, FrameworkElement Panel);
    static int _lastPage;   // reopening Settings shows the page you were on

    void BuildPages()
    {
        var pages = new List<PageItem>
        {
            new("Notifications", NotificationsPage),
            new("Look", LookPage),
            new("Printers & Library", PrintersPage),
            new("Server & clients", ServerPage),
            new("Claude", ClaudePage),
            new("Startup & updates", AppPage),
            new("Diagnostics", DiagnosticsPage),
            new("Help", HelpPage),
        };
        PageList.ItemsSource = pages;
        PageList.SelectedIndex = Math.Clamp(_lastPage, 0, pages.Count - 1);
        BuildHelp();
    }

    void WhatsNew_Click(object sender, RoutedEventArgs e) => WhatsNewWindow.ShowRecent(this);

    // ---- help -------------------------------------------------------------------------------

    /// <summary>Opens Settings on its Help page.</summary>
    public static void OpenHelp(Window owner, AppSettings settings, IReadOnlyList<PrinterViewModel> printers, Notifier notifier)
    {
        _lastPage = 7;
        Open(owner, settings, printers, notifier);
        if (_open != null) _open.PageList.SelectedIndex = 7;
    }

    readonly List<(Border Card, string Text)> _helpCards = [];

    void BuildHelp()
    {
        foreach (var section in HelpText.Sections)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = section.Title, Style = (Style)FindResource("Group") });
            foreach (var item in section.Items)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var dot = new TextBlock { Text = "•", Margin = new Thickness(2, 0, 10, 0) };
                dot.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
                // "Name: what it does" → the name in bold.
                var colon = item.IndexOf(": ", StringComparison.Ordinal);
                if (colon > 0 && colon < 50)
                {
                    text.Inlines.Add(new System.Windows.Documents.Run(item[..colon]) { FontWeight = FontWeights.SemiBold });
                    text.Inlines.Add(new System.Windows.Documents.Run(item[colon..]));
                }
                else text.Text = item;
                row.Children.Add(text);
                panel.Children.Add(row);
            }
            var card = new Border { Style = (Style)FindResource("Card"), Child = panel };
            HelpSections.Children.Add(card);
            _helpCards.Add((card, section.Title + "\n" + string.Join("\n", section.Items)));
        }
    }

    void HelpSearch_Changed(object sender, TextChangedEventArgs e)
    {
        var words = HelpSearch.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = 0;
        foreach (var (card, text) in _helpCards)
        {
            var match = words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
            card.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            if (match) shown++;
        }
        HelpNone.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void PageList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageList.SelectedItem is not PageItem page) return;
        foreach (var p in PageList.Items.OfType<PageItem>()) p.Panel.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        PageScroller.ScrollToTop();
        _lastPage = PageList.SelectedIndex;
    }

    /// <summary>Opens Settings on its Diagnostics page (e.g. from a problem notice).</summary>
    public static void OpenDiagnostics(Window owner, AppSettings settings, IReadOnlyList<PrinterViewModel> printers, Notifier notifier)
    {
        _lastPage = 6;
        Open(owner, settings, printers, notifier);
        if (_open != null) _open.PageList.SelectedIndex = 6;
    }

    // ---- diagnostics ------------------------------------------------------------------------

    readonly IReadOnlyList<PrinterViewModel> _printers = [];

    sealed record DiagRow(string Area, string Text, string Icon, Brush IconBrush, string State);

    void ShowDiagnostics() => DiagList.ItemsSource = Diagnostics.Summary(_printers).Select(i =>
        new DiagRow(i.Area, i.Text, i.Ok ? "" : "", i.Ok ? Colors2.Green : Colors2.Amber, i.Ok ? "OK" : "Problem")).ToList();

    void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(Diagnostics.Report(_printers));
            DiagResult.Text = "Copied. Paste it into a message or a chat with Claude.";
        }
        catch (Exception ex) { DiagResult.Text = "Couldn't copy: " + PlainError.Text(ex); }
    }

    void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(Log.FilePath)) Log.Info("Log opened from Settings");
            Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex) { DiagResult.Text = $"Couldn't open {Log.FilePath}: {ex.Message}"; }
    }

    bool _updating;

    void ShowUpdates()
    {
        if (_updating) return;
        var client = _settings.IsClient;
        CheckUpdatesButton.Visibility = UpdatesBox.Visibility = client ? Visibility.Collapsed : Visibility.Visible;
        // A newer version found (by the feed, or the server's on a client): update right here.
        UpdateNowButton.Visibility = App.UpdateVersion != null ? Visibility.Visible : Visibility.Collapsed;
        UpdateNowText.Text = App.UpdateVersion is { } nv ? $"Update to {nv}" : "Update now";
        UpdateStatus.Text = App.UpdateVersion is { } v
            ? $"ForgeControl {v} is available (this PC has {Installer.Version}). Updating restarts ForgeControl; prints keep going."
            : client ? $"This PC updates from {_settings.HubName ?? "its server"}: when the server runs a newer version, this PC installs it by itself (as soon as no other ForgeControl window is open)."
            : UpdateFeed.LastError is { } err ? $"Couldn't check for updates: {err}"
            : UpdateFeed.LastCheck is { } t ? $"Up to date (checked {t:h:mm tt})."
            : "Not checked yet.";
    }

    async void UpdateNow_Click(object sender, RoutedEventArgs e)
    {
        _updating = true;
        UpdateNowButton.IsEnabled = CheckUpdatesButton.IsEnabled = false;
        UpdateStatus.Text = "Downloading…";
        try
        {
            await App.UpdateAsync(new Progress<double>(p => UpdateStatus.Text = $"Downloading… {p:P0}"));
            UpdateStatus.Text = "Installing: ForgeControl closes and starts again in a moment.";
        }
        catch (Exception ex)
        {
            _updating = false;
            UpdateNowButton.IsEnabled = CheckUpdatesButton.IsEnabled = true;
            ShowUpdates();
            UpdateStatus.Text = "Couldn't update: " + PlainError.Text(ex);
        }
    }

    async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        UpdateStatus.Text = "Checking…";
        var was = _settings.UpdateFeedUrl;
        if (was == "off") _settings.UpdateFeedUrl = null;   // a check by hand works even with the daily one off
        try { await UpdateFeed.CheckAsync(); }
        finally { if (was == "off") _settings.UpdateFeedUrl = was; CheckUpdatesButton.IsEnabled = true; ShowUpdates(); }
    }

    void ShowRole() => RoleSummary.Text = _settings.Role switch
    {
        "hub" => $"ForgeControl Server · {_settings.Clients.Count} paired PC{(_settings.Clients.Count == 1 ? "" : "s")}",
        "client" when _settings.IsClient => $"ForgeControl Client of {_settings.HubName}",
        "client" => "ForgeControl Client, not connected yet",
        _ => "ForgeControl (just this PC)",
    };

    void Hub_Click(object sender, RoutedEventArgs e) => HubWindow.Open(this);

    void EditPrinters_Click(object sender, RoutedEventArgs e)
    {
        if (SetupWindow.EditPrinters(this) is not { } list) return;
        ((App)Application.Current).ApplyPrinters(list);
        ShowFolders();
    }

    void ShowFolders()
    {
        PrinterSummary.Text = _settings.Printers.Count == 0 ? "No printers yet."
            : string.Join("\n", _settings.Printers.Select(p => $"{p.Name}  ·  {p.Host}"));
        if (_settings.IsClient)
            PrinterSummary.Text += $"\nThis PC shows {_settings.HubName ?? "the server"}'s printers: add or remove them there. A name changed here goes to the server too.";
        // A client's Library is the server's: nothing to pick or open here.
        ProjectsPath.Text = _settings.IsClient ? $"On {_settings.HubName ?? "the server"}" : _settings.ProjectsFolder ?? "Not chosen yet";
        ChangeProjectsButton.Visibility = _settings.IsClient ? Visibility.Collapsed : Visibility.Visible;
        // Backups are the server's job too: a client's Library lives there.
        BackupPanel.Visibility = _settings.IsClient ? Visibility.Collapsed : Visibility.Visible;
        BackupPath.Text = _settings.BackupFolder is { Length: > 0 } b ? b : LibraryBackup.DefaultFolder();
        _filling = true;
        try { BackupEveryBox.SelectedIndex = _settings.BackupEvery == "week" ? 2 : _settings.BackupEvery == "off" ? 0 : 1; }
        finally { _filling = false; }
        ShowBackupState();
        BackupNowButton.IsEnabled = FullBackupButton.IsEnabled = _settings.ProjectsFolder is { Length: > 0 };
        BackupStatus.Text = LibraryBackup.List(_settings.BackupFolder is { Length: > 0 } b2 ? b2 : LibraryBackup.DefaultFolder()).FirstOrDefault() is { } last
            ? $"Last: {last.Label}. Back up now saves only what changed since then."
            : "No backup yet. Back up now makes the first one: a full copy.";
        PhotoFolders.Children.Clear();
        foreach (var p in _settings.Printers)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var clear = new Button { Content = "Clear", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0) };
            var change = new Button { Content = "Change…", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(clear, Dock.Right);
            DockPanel.SetDock(change, Dock.Right);
            clear.IsEnabled = !string.IsNullOrEmpty(p.PhotoFolder);
            clear.Click += (_, _) => { p.PhotoFolder = null; _settings.Save(); ShowFolders(); };
            change.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = $"{p.Name}: phone photo folder" };
                if (Directory.Exists(p.PhotoFolder)) dlg.InitialDirectory = p.PhotoFolder;
                if (dlg.ShowDialog(this) == true) { p.PhotoFolder = dlg.FolderName; _settings.Save(); ShowFolders(); }
            };
            row.Children.Add(clear);
            row.Children.Add(change);
            row.Children.Add(new TextBlock
            {
                Text = $"{p.Name}:  {(string.IsNullOrEmpty(p.PhotoFolder) ? "not set" : p.PhotoFolder)}",
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            PhotoFolders.Children.Add(row);
        }
    }


    void ChangeProjects_Click(object sender, RoutedEventArgs e)
    {
        ProjectsFolderWindow.Ask(this);
        ShowFolders();
    }

    void ChangeBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Backup folder" };
        var current = _settings.BackupFolder is { Length: > 0 } b ? b : LibraryBackup.DefaultFolder();
        if (Directory.Exists(current)) dlg.InitialDirectory = current;
        if (dlg.ShowDialog(this) != true) return;
        _settings.BackupFolder = dlg.FolderName;
        _settings.Save();
        ShowFolders();
    }

    async void BackupNow_Click(object sender, RoutedEventArgs e) => await RunBackup(full: false);

    async void FullBackup_Click(object sender, RoutedEventArgs e) => await RunBackup(full: true);

    void BackupEvery_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        _settings.BackupEvery = (BackupEveryBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "day";
        _settings.Save();
        ShowBackupState();
        Log.Info($"Automatic Library backup: {_settings.BackupEvery}");
    }

    /// <summary>What the automatic backup is set to, and how the last one went.</summary>
    void ShowBackupState()
    {
        var last = _settings.BackupLastAt is { } at ? $" Last backup: {at:yyyy-MM-dd HH:mm}." : " No backup yet.";
        BackupLastText.Text = _settings.BackupEvery switch
        {
            "off" => "Automatic backups are off." + last,
            "week" => "Every week: the first one runs within 10 minutes." + last,
            _ => "Every day: the first one runs within 10 minutes." + last,
        };
        if (!_settings.BackupLastOk && _settings.BackupLastResult.Length > 0)
            BackupLastText.Text += " Last try: " + _settings.BackupLastResult;
    }

    /// <summary>Runs a backup (full or only the changes) and says how it went.</summary>
    async Task RunBackup(bool full)
    {
        if (_settings.ProjectsFolder is not { Length: > 0 }) return;
        BackupNowButton.IsEnabled = FullBackupButton.IsEnabled = ChangeBackupButton.IsEnabled = false;
        BackupStatus.Text = "Backing up…";
        try
        {
            var progress = new Progress<string>(s => BackupStatus.Text = s);
            var outcome = await BackupRunner.RunAsync(_settings, full, progress);
            BackupStatus.Text = outcome.Text;
            ShowBackupState();
        }
        finally
        {
            BackupNowButton.IsEnabled = FullBackupButton.IsEnabled = _settings.ProjectsFolder is { Length: > 0 };
            ChangeBackupButton.IsEnabled = true;
        }
    }

    void Restore_Click(object sender, RoutedEventArgs e) => RestoreWindow.Open(this, _settings);

    void Duplicates_Click(object sender, RoutedEventArgs e) => DuplicateWindow.Open(this, _settings);

    void Apply()
    {
        _settings.CloseToTray = CloseToTrayBox.IsChecked == true;
        _settings.TrashPhotosAfterSuccess = TrashPhotosBox.IsChecked == true;
        var webRtcChanged = _settings.CameraWebRtc != (WebRtcBox.IsChecked == true);
        _settings.CameraWebRtc = WebRtcBox.IsChecked == true;
        if (UpdatesBox.IsChecked == true) { if (_settings.UpdateFeedUrl == "off") _settings.UpdateFeedUrl = null; }
        else _settings.UpdateFeedUrl = "off";
        if (ClaudeModelBox.SelectedValue is string model) _settings.ClaudeModel = model;
        if (ClaudeEffortBox.SelectedValue is string effort) _settings.ClaudeEffort = effort;
        _settings.ClaudeAskAll = ClaudeAskAllBox.IsChecked == true;
        _settings.WatchDownloads = WatchDownloadsBox.IsChecked == true;
        DownloadWatcher.Apply(_settings);
        try
        {
            var wantStartup = StartupBox.IsChecked == true;
            if (wantStartup != StartupRegistration.IsEnabled) StartupRegistration.Set(wantStartup);
        }
        catch (Exception e)
        {
            Ask.Show($"Couldn't change \"Start with Windows\": {PlainError.Text(e)}", "Start with Windows", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        _settings.PrinterCardWidth = CardWidthAfter((CardSizeBox.SelectedItem as ComboBoxItem)?.Tag as string, _cardSizeOpened, _settings.PrinterCardWidth);
        _settings.Save();
        (Application.Current.MainWindow as MainWindow)?.CardsChanged();
        if (webRtcChanged) CameraFeed.SettingChanged();
    }

    async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (TestPrinterBox.SelectedItem is not PrinterViewModel p) return;
        TestResult.Text = "Sending…";
        try
        {
            await _notifier.ShowAsync(new PrinterAlert(p, AlertKind.Test,
                $"Test from {p.Name}",
                p.HasJob ? $"{p.JobTitle}: {p.JobSubtitle}, {p.TimeLeftText}." : $"Status: {p.StatusText}."));
            TestResult.Text = "Sent. It should appear in the corner of the screen. If it doesn't, check Windows Settings → System → Notifications → ForgeControl.";
        }
        catch (Exception ex)
        {
            TestResult.Text = "Couldn't send: " + PlainError.Text(ex);
        }
    }

    // ---- phone alerts -------------------------------------------------------------------------

    /// <summary>Phone alerts are sent by the server (or a single PC): a client only says where they come from.</summary>
    void ShowPhone()
    {
        var client = _settings.IsClient;
        PhoneAlertsPanel.Visibility = client ? Visibility.Collapsed : Visibility.Visible;
        PhoneClientNote.Visibility = client ? Visibility.Visible : Visibility.Collapsed;
        PhoneClientNote.Text = $"Phone alerts are sent by {_settings.HubName ?? "the server"}: turn them on in its Settings.";
        PhoneTopicBox.Text = _settings.Notifications.PhoneTopic ?? "";
    }

    void PhoneBox_Checked(object sender, RoutedEventArgs e)
    {
        var n = _settings.Notifications;
        if (string.IsNullOrWhiteSpace(n.PhoneTopic)) n.PhoneTopic = PhoneAlerts.NewTopic();
        _settings.Save();
        PhoneTopicBox.Text = n.PhoneTopic;
    }

    void CopyTopic_Click(object sender, RoutedEventArgs e)
    {
        if (PhoneTopicBox.Text.Length == 0) return;
        try { Clipboard.SetText(PhoneTopicBox.Text); PhoneResult.Text = "Topic copied."; }
        catch { PhoneResult.Text = "Couldn't copy it: select the topic and press Ctrl+C."; }
    }

    async void PhoneTest_Click(object sender, RoutedEventArgs e)
    {
        PhoneResult.Text = "Sending…";
        _settings.Save();
        try
        {
            await PhoneAlerts.SendTestAsync(_settings);
            PhoneResult.Text = $"Sent through {PhoneAlerts.ServerName(_settings)}. It should arrive on every phone subscribed to the topic in a few seconds.";
        }
        catch (Exception ex) { PhoneResult.Text = "Couldn't send it: " + PlainError.Text(ex); }
    }

    void Licenses_Click(object sender, RoutedEventArgs e) => new LicensesWindow { Owner = this }.Show();

    void Done_Click(object sender, RoutedEventArgs e) => Close();
}
