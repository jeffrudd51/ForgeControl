using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Text.Json.Nodes;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// One printer in detail: the files on it (print, delete, clean up ForgeControl's uploads), its job history, and its
/// heaters. Talks to the printer directly, so it works on the server and on clients alike.
/// </summary>
public partial class PrinterWindow : Window
{
    static readonly Dictionary<PrinterViewModel, PrinterWindow> OpenWindows = new();

    public static void Open(PrinterViewModel p)
    {
        if (OpenWindows.TryGetValue(p, out var w)) { w.Activate(); return; }
        w = new PrinterWindow(p) { Owner = Application.Current.MainWindow };
        OpenWindows[p] = w;
        w.Closed += (_, _) => OpenWindows.Remove(p);
        w.Show();
    }

    readonly PrinterViewModel _p;
    List<FileRow> _files = new();
    bool _filesLoaded, _historyLoaded;

    PrinterWindow(PrinterViewModel p)
    {
        InitializeComponent();
        BarFit.Attach(HeaderBar, HeaderButtons, 330);
        BarFit.Attach(FilesBar, FilesBarButtons, 240);
        WindowHelper.KeepOwnerInFront(this);
        _p = p;
        DataContext = p;
        Title = $"{p.Name} · Printer";
        HeaterList.ItemsSource = PrinterFiles.Heaters(p).Select(h => new HeaterRow(h.Object, h.Label)).ToList();
        RefreshLive();
        p.Changed += RefreshLive;
        Closed += (_, _) => p.Changed -= RefreshLive;
        Loaded += (_, _) => { if (Tabs.SelectedItem == FilesTab && !_filesLoaded) _ = LoadFilesAsync(); };
    }

    void MultiAce_Click(object sender, RoutedEventArgs e) => OpenPage("multiace/", "MultiACE");
    void FirmwareConfig_Click(object sender, RoutedEventArgs e) => OpenPage("firmware-config/", "Firmware Config");

    async void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save a printer report",
            Filter = "Text file (*.txt)|*.txt",
            FileName = $"printer-report-{_p.Kind}-{DateTime.Now:yyyyMMdd-HHmm}.txt",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            Status($"Saving the report for {_p.Name}…");
            await PrinterReport.SaveAsync(_p, dlg.FileName);
            Status($"Saved the printer report to {dlg.FileName}");
        }
        catch (Exception ex) { Status("Couldn't save the report: " + PlainError.Text(ex), true); }
    }

    void OpenPage(string path, string what)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_p.WebUrl(path)) { UseShellExecute = true });
            Status($"Opened {_p.Name}'s {what} page in your browser.");
        }
        catch (Exception ex) { Status($"Couldn't open {what}: {PlainError.Text(ex)}", error: true); }
    }

    string CurrentFile => _p.PrintState is "printing" or "paused" ? J.Str(_p.Status("print_stats")?["filename"]) ?? "" : "";

    void Status(string text, bool error = false)
    {
        StatusLine.Text = text;
        StatusLine.Foreground = error ? Colors2.Red : (Brush)FindResource("TextFillColorSecondaryBrush");
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs || !IsLoaded) return;   // the first tab is selected while the window is still being built
        Status("");   // a message belongs to the tab it came from
        if (Tabs.SelectedItem == FilesTab && !_filesLoaded) _ = LoadFilesAsync();
        if (Tabs.SelectedItem == HistoryTab && !_historyLoaded) _ = LoadHistoryAsync();
        if (Tabs.SelectedItem == ConsoleTab && !_consoleLoaded) _ = LoadConsoleAsync();
        if (Tabs.SelectedItem == AceTab) _ = LoadAceOptionsAsync();
        if (Tabs.SelectedItem == PrefsTab) ShowPrefs();
        if (Tabs.SelectedItem == PlugTab) { ShowPlug(); _ = RefreshAndShowPlugAsync(); }
    }

    // ---- smart plug (a Shelly plug that follows the chamber light) -------------------------------

    /// <summary>Shows the saved address and the plug's real state (read from the plug, polled every 5 s).</summary>
    void ShowPlug()
    {
        var saved = _p.Config.PlugHost ?? "";
        if (!PlugAddressBox.IsKeyboardFocusWithin || PlugAddressBox.Text.Trim() == saved) PlugAddressBox.Text = saved;
        ShowPlugState();
        if (App.Settings.IsClient)
        {
            // The server switches the plug; its address comes from the server's printer settings.
            PlugAddressBox.IsEnabled = PlugSaveButton.IsEnabled = PlugClearButton.IsEnabled = PlugRefreshButton.IsEnabled = false;
            PlugStatus.Text = "The server switches the plug, so set its address on the server's ForgeControl.";
            PlugStatus.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
            return;
        }
        if (_p.PlugNote.Length > 0)
        {
            PlugStatus.Text = _p.PlugNote;
            PlugStatus.Foreground = Colors2.Red;
        }
        else if (_p.HasPlug)
        {
            PlugStatus.Text = "This is the plug's real state, read from the plug. It follows the chamber light exactly; if something else switches the plug, ForgeControl switches it back within a few seconds.";
            PlugStatus.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        }
        else
        {
            PlugStatus.Text = "";
            PlugStatus.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        }
    }

    void ShowPlugState()
    {
        PlugStateText.Text = _p.PlugStateText;
        PlugRefreshButton.IsEnabled = _p.HasPlug;
    }

    async Task RefreshAndShowPlugAsync()
    {
        if (!_p.HasPlug) return;
        PlugStatus.Text = "Asking the plug…";
        PlugStatus.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        await _p.RefreshPlugAsync();
        if (Tabs.SelectedItem == PlugTab) ShowPlug();
    }

    async void PlugRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAndShowPlugAsync();

    async void PlugSave_Click(object sender, RoutedEventArgs e)
    {
        var text = PlugAddressBox.Text.Trim();
        if (text.Length == 0) { PlugClear(); return; }
        if (_p.SetPlugAddress(text) is { } err)
        {
            PlugStatus.Text = err;
            PlugStatus.Foreground = Colors2.Red;
            return;
        }
        ShowPlugState();
        await RefreshAndShowPlugAsync();
        if (_p.PlugNote.Length == 0 && Tabs.SelectedItem == PlugTab)
        {
            PlugStatus.Text = $"Saved. The plug at {text} answered: {_p.PlugStateText.ToLowerInvariant()}.";
            PlugStatus.Foreground = Colors2.Green;
        }
    }

    void PlugClear_Click(object sender, RoutedEventArgs e) => PlugClear();

    void PlugClear()
    {
        _p.SetPlugAddress(null);
        PlugAddressBox.Text = "";
        ShowPlug();
        PlugStatus.Text = "Plug removed. The chamber light still works by itself.";
        PlugStatus.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
    }


    // ---- MultiACE settings ------------------------------------------------------------------------

    /// <summary>The printer settings MultiACE's slicer plugin offers, in its order, with what each does.</summary>
    public static readonly (string Key, string Title, string What)[] AceOptionList =
    [
        ("airprint", "Air print detection", "Pauses the print when a lane stops feeding, before the nozzle prints air or grinds the filament. You can resume it."),
        ("quad", "Quad Replenish", "When a spool runs out, reloads the toolhead from another slot with the same filament and color, and carries on."),
        ("replenish", "Stock replenish", "The printer's own refill: when a spool runs out, it switches to another toolhead holding the same filament."),
        ("noodle", "Spaghetti detection", "The camera watches for a print that has come loose and pauses it."),
        ("clean_bed", "Objects on the bed", "The camera checks that the bed is clear before a print starts."),
        ("led_off", "Light off when done", "Turns the chamber light off when a print ends."),
    ];

    bool _aceLoading;

    async Task LoadAceOptionsAsync()
    {
        if (_aceLoading) return;
        _aceLoading = true;
        AceOptionsStatus.Text = "Reading the settings…";
        try { ShowAceOptions(await _p.MultiAce.OptionsAsync()); AceOptionsStatus.Text = ""; }
        catch (Exception ex) { AceOptionsStatus.Text = $"Couldn't read MultiACE's settings: {PlainError.Text(ex)}"; }
        finally { _aceLoading = false; }
    }

    void ShowAceOptions(JsonObject o)
    {
        AceOptions.Children.Clear();
        foreach (var (key, title, what) in AceOptionList)
        {
            if (o[key] is not JsonValue v || !v.TryGetValue<bool>(out var on)) continue;   // this printer doesn't have it
            var box = new CheckBox { IsChecked = on, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(box, title);
            box.Click += async (_, _) => await SetAceOptionAsync(key, JsonValue.Create(box.IsChecked == true), title);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Caption"), TextTrimming = TextTrimming.None });
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            if (J.Str(o[key + "_sens"]) is { } sens)
            {
                // A camera check's sensitivity: high catches more, and pauses more often for nothing.
                var pick = new ComboBox { Width = 150, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                                          ItemsSource = new[] { "Sensitivity high", "Sensitivity low" }, SelectedIndex = sens == "high" ? 0 : 1,
                                          ToolTip = "High catches more, but stops more often when nothing is wrong." };
                System.Windows.Automation.AutomationProperties.SetName(pick, title + " sensitivity");
                pick.SelectionChanged += async (_, _) =>
                    await SetAceOptionAsync(key + "_sens", JsonValue.Create(pick.SelectedIndex == 0 ? "high" : "low"), title + " sensitivity");
                DockPanel.SetDock(pick, Dock.Right);
                row.Children.Add(pick);
            }
            row.Children.Add(text);
            AceOptions.Children.Add(row);
        }
        if (AceOptions.Children.Count == 0)
            AceOptions.Children.Add(new TextBlock { Text = "This MultiACE doesn't offer these settings.", Style = (Style)FindResource("Caption") });
    }

    async Task SetAceOptionAsync(string key, JsonNode value, string title)
    {
        AceOptions.IsEnabled = false;
        AceOptionsStatus.Text = $"Saving {title}…";
        try
        {
            await _p.MultiAce.SetOptionAsync(key, value);
            Log.Info($"{_p.Name}: MultiACE setting {key} = {value.ToJsonString()}");
            ShowAceOptions(await _p.MultiAce.OptionsAsync());   // what the printer has now
            AceOptionsStatus.Text = $"Saved {title}.";
        }
        catch (Exception ex)
        {
            AceOptionsStatus.Text = $"Couldn't save {title}: {PlainError.Text(ex)}";
            try { ShowAceOptions(await _p.MultiAce.OptionsAsync()); } catch { }
        }
        finally { AceOptions.IsEnabled = true; }
    }
    // ---- print preferences (the printer's own print_task_config, U1 only) --------------------------

    bool _prefsSending;
    string _prefsKey = "";

    /// <summary>
    /// Shows the printer's own values: light off when done and tangle detection; without MultiACE also the two spool
    /// change settings. They change only on a click here (MultiACE handles its own spool change: Quad Replenish).
    /// </summary>
    public void ShowPrefs()
    {
        if (_prefsSending || !_p.IsU1) return;
        var state = _p.Status("print_task_config");
        var multi = _p.Features.MultiAce && _p.Ace != null;
        var prefs = PrintOptions.PrefsFor(multi);
        var key = string.Join(",", prefs.Select(x => J.Bool(state?[x.Key]) ? "1" : "0"));
        PrefsIntro.Text = "The printer's own settings for every print. They show what the printer reports now and change only when you click one here." +
                          (multi ? " MultiACE changes to another spool itself: its spool-change settings are in the MultiACE tab." : "");
        if (key == _prefsKey && PrefsList.Children.Count > 0) return;
        _prefsKey = key;
        PrefsList.Children.Clear();
        foreach (var pref in prefs)
        {
            var box = new CheckBox { IsChecked = J.Bool(state?[pref.Key]), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(box, pref.Title);
            var chosen = pref;
            box.Click += async (_, _) => await SetPrefAsync(chosen, box.IsChecked == true);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = pref.Title, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = pref.What, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Caption"), TextTrimming = TextTrimming.None });
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            row.Children.Add(text);
            PrefsList.Children.Add(row);
        }
        if (PrefsList.Children.Count == 0)
            PrefsList.Children.Add(new TextBlock { Text = "This printer doesn't report print preferences.", Style = (Style)FindResource("Caption") });
    }

    async Task SetPrefAsync(PrintOptions.PrinterPreference pref, bool on)
    {
        _prefsSending = true;
        PrefsList.IsEnabled = false;
        PrefsStatus.Text = $"Saving {pref.Title}…";
        try
        {
            await _p.GcodeAsync(PrintOptions.PreferenceLine(pref.Param, on));
            Log.Info($"{_p.Name}: print preference {pref.Param} = {(on ? 1 : 0)}");
            PrefsStatus.Text = $"Saved: {pref.Title} is {(on ? "on" : "off")}.";
        }
        catch (Exception ex) { PrefsStatus.Text = $"Couldn't save {pref.Title}: {PlainError.Text(ex)}"; }
        finally
        {
            _prefsSending = false;
            PrefsList.IsEnabled = true;
            _prefsKey = "";
            ShowPrefs();   // the printer's value now (the old one again if it refused)
        }
    }

    /// <summary>Printer state changed: heaters, which file is printing, what can be started.</summary>
    void RefreshLive()
    {
        var busy = _p.PrintState is "printing" or "paused";
        // U1-only pages and tabs follow the printer's features; a Kobra never offers them.
        FirmwareConfigButton.Visibility = _p.IsU1 ? Visibility.Visible : Visibility.Collapsed;
        MultiAceButton.Visibility = _p.Features.MultiAce && _p.Ace != null ? Visibility.Visible : Visibility.Collapsed;
        AceTab.Visibility = MultiAceButton.Visibility;
        PrefsTab.Visibility = _p.IsU1 ? Visibility.Visible : Visibility.Collapsed;
        if (Tabs.SelectedItem == PrefsTab) ShowPrefs();
        if (Tabs.SelectedItem == PlugTab)
        {
            ShowPlugState();
            if (!PlugStatus.Text.StartsWith("Asking", StringComparison.Ordinal) && !PlugStatus.Text.StartsWith("Saved", StringComparison.Ordinal)) ShowPlug();
        }
        FilesTab.Visibility = _p.Features.Files ? Visibility.Visible : Visibility.Collapsed;
        HistoryTab.Visibility = _p.Features.History ? Visibility.Visible : Visibility.Collapsed;
        ConsoleTab.Visibility = _p.Features.Console ? Visibility.Visible : Visibility.Collapsed;
        foreach (var h in HeaterList.ItemsSource.OfType<HeaterRow>()) h.Update(_p.Status(h.Object));
        TempsLocked.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        HeaterList.IsEnabled = !busy && _p.IsOnline;
        CoolDownButton.IsEnabled = !busy && _p.IsOnline;
        var current = CurrentFile;
        foreach (var f in _files) f.Refresh(current, _p.CanStartPrint);
        foreach (var j in JobList.ItemsSource?.OfType<JobRow>() ?? []) j.Refresh(_p.CanStartPrint);
    }

    // ---- files ------------------------------------------------------------------------------

    void RefreshFiles_Click(object sender, RoutedEventArgs e) => _ = LoadFilesAsync();

    async Task LoadFilesAsync()
    {
        _filesLoaded = true;
        Status($"Reading the files on {_p.Name}…");
        try
        {
            var list = await PrinterFiles.ListAsync(_p.Moonraker);
            var current = CurrentFile;
            _files = list.Select(f => new FileRow(f)).ToList();
            foreach (var f in _files) f.Refresh(current, _p.CanStartPrint);
            ShowFiles();
            _ = ShowDiskAsync();
            Status($"{_files.Count} file{(_files.Count == 1 ? "" : "s")} on {_p.Name}.");
            // Details and pictures fill in as they arrive, newest first.
            foreach (var row in _files.ToList())
            {
                if (!IsLoaded) return;
                try
                {
                    await PrinterFiles.ReadMetadataAsync(_p.Moonraker, row.File);
                    row.Picture = await PrinterFiles.PictureAsync(_p.Moonraker, row.File.ThumbnailPath);
                    row.Describe();
                }
                catch { /* the row keeps its size and date */ }
            }
        }
        catch (Exception ex) { Status($"Couldn't read the files: {PlainError.Text(ex)}", true); }
    }

    async Task ShowDiskAsync()
    {
        try
        {
            if (await PrinterFiles.DiskAsync(_p.Moonraker) is { } d && d.Total > 0)
                DiskText.Text = $"{Size(d.Free)} free of {Size(d.Total)}";
        }
        catch { DiskText.Text = ""; }
    }

    void Filter_Changed(object sender, RoutedEventArgs e) => ShowFiles();

    void ShowFiles()
    {
        if (!IsInitialized) return;
        var q = SearchBox.Text.Trim();
        var shown = _files.Where(f => (OnlyOursBox.IsChecked != true || f.File.FromForgeControl)
                                      && (q.Length == 0 || f.File.Path.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        FileList.ItemsSource = shown;
        FilesEmpty.Text = _files.Count == 0 ? "No files on this printer." : "Nothing matches.";
        FilesEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    async void PrintFile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FileRow row) await PrintAsync(row.File.Path, row.Title);
    }

    async void DeleteFile_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FileRow row) return;
        if (Ask.Show(this, $"Delete \"{row.Title}\" from {_p.Name}?\n\nThis removes the file from the printer. It can't be undone there" +
                                  (row.File.FromForgeControl ? ", but the Library keeps its own copy." : "."),
                "Delete file", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            await PrinterFiles.DeleteAsync(_p.Moonraker, row.File.Path);
            _files.Remove(row);
            ShowFiles();
            _ = ShowDiskAsync();
            Status($"Deleted {row.Title}.");
        }
        catch (Exception ex) { Status($"Couldn't delete it: {PlainError.Text(ex)}", true); }
    }

    async void Cleanup_Click(object sender, RoutedEventArgs e)
    {
        if (!_filesLoaded) await LoadFilesAsync();
        var current = CurrentFile;
        var ours = _files.Where(f => f.File.FromForgeControl && f.File.Path != current).ToList();
        if (ours.Count == 0) { Status("There are no ForgeControl uploads to clean up."); return; }
        var size = ours.Sum(f => f.File.Size);
        if (Ask.Show(this,
                $"Delete {ours.Count} file{(ours.Count == 1 ? "" : "s")} ({Size(size)}) that ForgeControl sent to {_p.Name}?\n\n" +
                "These are copies in the printer's ForgeControl folder. The Library keeps the originals and sends them again when you print." +
                (PrintService.IsOurs(current) ? "\n\nThe file printing now is kept." : ""),
                "Clean up uploads", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var done = 0;
        foreach (var f in ours)
        {
            Status($"Deleting {++done} of {ours.Count}…");
            try { await PrinterFiles.DeleteAsync(_p.Moonraker, f.File.Path); _files.Remove(f); }
            catch (Exception ex) { Status($"Stopped at {f.Title}: {PlainError.Text(ex)}", true); ShowFiles(); return; }
        }
        ShowFiles();
        _ = ShowDiskAsync();
        Status($"Deleted {ours.Count} upload{(ours.Count == 1 ? "" : "s")}, {Size(size)} freed.");
    }

    // ---- history ----------------------------------------------------------------------------

    void RefreshHistory_Click(object sender, RoutedEventArgs e) => _ = LoadHistoryAsync();

    async Task LoadHistoryAsync()
    {
        _historyLoaded = true;
        Status($"Reading {_p.Name}'s print history…");
        try
        {
            var jobs = await PrinterFiles.HistoryAsync(_p.Moonraker);
            var rows = jobs.Select(j => new JobRow(j)).ToList();
            foreach (var r in rows) r.Refresh(_p.CanStartPrint);
            JobList.ItemsSource = rows;
            var ended = jobs.Where(j => j.Status != "in_progress").ToList();
            var ok = ended.Count(j => j.Status == "completed");
            var hours = jobs.Sum(j => j.PrintSeconds) / 3600;
            var kg = jobs.Sum(j => j.FilamentGrams) / 1000;
            HistorySummary.Text = jobs.Count == 0 ? "No prints recorded yet."
                : $"{jobs.Count} print{(jobs.Count == 1 ? "" : "s")}  ·  {hours:0} h printing" +
                  (ended.Count > 0 ? $"  ·  {100.0 * ok / ended.Count:0}% finished" : "") +
                  (kg > 0 ? $"  ·  {kg:0.0} kg filament" : "");
            Status(jobs.Count >= 200 ? "Showing the latest 200 prints." : "");
            foreach (var r in rows.ToList())
            {
                if (!IsLoaded) return;
                r.Picture = await PrinterFiles.PictureAsync(_p.Moonraker, r.Job.ThumbnailPath);
            }
        }
        catch (Exception ex) { Status($"Couldn't read the history: {PlainError.Text(ex)}", true); }
    }

    async void Reprint_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is JobRow row) await PrintAsync(row.Job.File, row.Title);
    }

    // ---- printing a file that's on the printer ---------------------------------------------

    async Task PrintAsync(string path, string title)
    {
        if (!_p.CanStartPrint) { Status($"{_p.Name} can't start a print right now ({_p.StatusText.ToLowerInvariant()}).", true); return; }
        if (Ask.Show(this, $"Print \"{title}\" on {_p.Name}?\n\nMake sure the bed is clear first.",
                "Print", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            Status("Setting toolheads to print as sliced…");
            await _p.ResetToolMapAsync();
            Status($"Starting on {_p.Name}…");
            var started = await _p.StartPrintAsync(path);
            if (!App.Settings.IsClient) JobOrigins.Set(_p.Name, JobOrigins.Server, started);
            Status($"Started {title} on {_p.Name}.");
        }
        catch (Exception ex) { Status($"Couldn't start it: {PlainError.Text(ex)}", true); }
    }

    // ---- heaters ----------------------------------------------------------------------------

    async void SetHeater_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HeaterRow h) return;
        if (!double.TryParse(h.Entry.Replace("°", "").Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var t) || t < 0 || t > (h.IsBed ? 120 : 320))
        {
            Status($"Enter a temperature for {h.Label} between 0 and {(h.IsBed ? 120 : 320)} °C.", true);
            return;
        }
        await SetAsync(h, t);
    }

    async void HeaterOff_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is HeaterRow h) await SetAsync(h, 0);
    }

    async Task SetAsync(HeaterRow h, double t)
    {
        try
        {
            await PrinterFiles.SetTargetAsync(_p, h.Object, t);
            Status(t > 0 ? $"{h.Label} heating to {t:0}°." : $"{h.Label} off.");
        }
        catch (Exception ex) { Status($"Couldn't set {h.Label}: {PlainError.Text(ex)}", true); }
    }

    async void CoolDown_Click(object sender, RoutedEventArgs e)
    {
        try { await PrinterFiles.AllOffAsync(_p); Status("All heaters off."); }
        catch (Exception ex) { Status($"Couldn't turn the heaters off: {PlainError.Text(ex)}", true); }
    }

    // ---- console and macros -----------------------------------------------------------------

    readonly System.Collections.ObjectModel.ObservableCollection<ConsoleLine> _console = new();
    readonly List<string> _sent = new();
    int _historyPos;
    List<MacroRow> _macros = new();
    bool _consoleLoaded;
    const int MaxLines = 1000;

    bool Busy => _p.PrintState is "printing" or "paused";

    async Task LoadConsoleAsync()
    {
        _consoleLoaded = true;
        ConsoleList.ItemsSource = _console;
        _p.Moonraker.GcodeResponse += OnGcodeResponse;
        Closed += (_, _) => _p.Moonraker.GcodeResponse -= OnGcodeResponse;
        try
        {
            foreach (var (time, text, command) in await PrinterFiles.ConsoleBacklogAsync(_p.Moonraker))
                AddLine(command ? "> " + text : text, command, time);
            AddLine($"— {_p.Name}'s recent console above · live from here —", false, DateTime.Now, Colors2.Gray);
        }
        catch (Exception ex) { AddLine($"!! Couldn't read the console: {PlainError.Text(ex)}", false, DateTime.Now); }
        try
        {
            _macros = (await PrinterFiles.MacrosAsync(_p.Moonraker)).Select(m => new MacroRow(m.Name, m.Description)).ToList();
            ShowMacros();
        }
        catch (Exception ex) { MacrosNote.Text = $"Couldn't read the macros: {PlainError.Text(ex)}"; }
    }

    void OnGcodeResponse(string line) => AddLine(line, false, DateTime.Now);

    void AddLine(string text, bool command, DateTime when, Brush? brush = null)
    {
        brush ??= command ? Colors2.Blue
                : text.StartsWith("!!") || text.StartsWith("Error", StringComparison.OrdinalIgnoreCase) ? Colors2.Red
                : text.StartsWith("//") ? (Brush)FindResource("TextFillColorSecondaryBrush")
                : (Brush)FindResource("TextFillColorPrimaryBrush");
        var atEnd = ConsoleList.Items.Count == 0 || IsScrolledToEnd();
        _console.Add(new ConsoleLine(text, brush, when.ToString("h:mm:ss tt")));
        while (_console.Count > MaxLines) _console.RemoveAt(0);
        if (atEnd) ConsoleList.ScrollIntoView(_console[^1]);
    }

    bool IsScrolledToEnd()
    {
        var sv = FindScroll(ConsoleList);
        return sv == null || sv.VerticalOffset >= sv.ScrollableHeight - 2;
    }

    static ScrollViewer? FindScroll(DependencyObject d)
    {
        if (d is ScrollViewer s) return s;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScroll(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
        return null;
    }

    void ConsoleInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case System.Windows.Input.Key.Enter:
                _ = SendAsync(ConsoleInput.Text);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Up when _sent.Count > 0:
                _historyPos = Math.Max(0, _historyPos - 1);
                SetInput(_sent[_historyPos]);
                e.Handled = true;
                break;
            case System.Windows.Input.Key.Down when _sent.Count > 0:
                _historyPos = Math.Min(_sent.Count, _historyPos + 1);
                SetInput(_historyPos < _sent.Count ? _sent[_historyPos] : "");
                e.Handled = true;
                break;
        }
    }

    void SetInput(string text)
    {
        ConsoleInput.Text = text;
        ConsoleInput.CaretIndex = text.Length;
        ConsoleInput.Focus();
    }

    void Send_Click(object sender, RoutedEventArgs e) => _ = SendAsync(ConsoleInput.Text);

    void ClearConsole_Click(object sender, RoutedEventArgs e) => _console.Clear();

    /// <summary>Sends a command. While printing (and for restarts) it asks first; an emergency stop (M112) never waits.</summary>
    async Task SendAsync(string text, bool confirmed = false)
    {
        var cmd = text.Trim();
        if (cmd.Length == 0) return;
        var word = cmd.Split(' ', 2)[0].ToUpperInvariant();
        if (!confirmed && word != "M112")
        {
            string? why = word is "FIRMWARE_RESTART" or "RESTART"
                ? $"{word} restarts Klipper on {_p.Name}." + (Busy ? " The print in progress will stop." : "")
                : Busy ? $"{_p.Name} is {_p.PrintState}. Commands sent now can affect the print." : null;
            if (why != null && Ask.Show(this, $"Send \"{cmd}\"?\n\n{why}", "Console", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        if (_sent.Count == 0 || _sent[^1] != cmd) _sent.Add(cmd);
        _historyPos = _sent.Count;
        if (ConsoleInput.Text.Trim() == cmd) ConsoleInput.Text = "";
        AddLine("> " + cmd, true, DateTime.Now);
        try
        {
            // Replies arrive as console lines; this only waits for Klipper to finish (macros may take minutes).
            await _p.GcodeAsync(cmd, timeoutSeconds: 600);
        }
        catch (Exception ex) { AddLine("!! " + PlainError.Text(ex), false, DateTime.Now); }
    }

    void MacroSearch_Changed(object sender, TextChangedEventArgs e) => ShowMacros();

    void ShowMacros()
    {
        if (!IsInitialized) return;
        var q = MacroSearch.Text.Trim();
        MacroList.ItemsSource = _macros.Where(m => q.Length == 0 || m.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                                    || m.Description.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        if (_macros.Count == 0) MacrosNote.Text = "This printer has no macros to show.";
    }

    async void RunMacro_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MacroRow m) return;
        var text = $"Run {m.Name} on {_p.Name}?" + (m.Description.Length > 0 ? $"\n\n{m.Description}" : "") +
                   (Busy ? $"\n\n{_p.Name} is {_p.PrintState}: this can affect the print." : "");
        if (Ask.Show(this, text, "Run macro", MessageBoxButton.YesNo, Busy ? MessageBoxImage.Warning : MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await SendAsync(m.Name, confirmed: true);
    }

    void MacroToConsole_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MacroRow m) SetInput(m.Name + " ");
    }

    public sealed record ConsoleLine(string Text, Brush Brush, string When);
    public sealed record MacroRow(string Name, string Description);

    static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";

    // ---- rows -------------------------------------------------------------------------------

    public sealed class FileRow(PrinterFile file) : ObservableObject
    {
        public PrinterFile File { get; } = file;
        public string Title { get; } = NameCleaner.JobName(file.Path);

        ImageSource? _picture;
        string _sub = "";
        bool _printing, _canPrint, _canDelete = true;
        public ImageSource? Picture { get => _picture; set => Set(ref _picture, value); }
        public string Sub { get => _sub; private set => Set(ref _sub, value); }
        public bool IsPrinting { get => _printing; private set => Set(ref _printing, value); }
        public bool CanPrint { get => _canPrint; private set => Set(ref _canPrint, value); }
        public bool CanDelete { get => _canDelete; private set => Set(ref _canDelete, value); }

        public void Refresh(string current, bool printerFree)
        {
            IsPrinting = current.Length > 0 && current == File.Path;
            CanPrint = printerFree;
            CanDelete = !IsPrinting;
            Describe();
        }

        public void Describe()
        {
            var parts = new List<string>();
            if (File.EstimatedSeconds > 0) parts.Add(Fmt.Duration(File.EstimatedSeconds));
            if (File.FilamentGrams > 0) parts.Add($"{File.FilamentGrams:0} g");
            if (NameCleaner.SuffixNote(File.Path) is { Length: > 0 } note) parts.Add(note);
            parts.Add(File.Modified.ToString("MMM d, h:mm tt"));
            parts.Add($"{File.Size / 1048576.0:0.#} MB");
            if (File.Folder.Length > 0) parts.Add(File.Folder + "/");
            Sub = string.Join("  ·  ", parts);
        }
    }

    public sealed class JobRow(PrinterJob job) : ObservableObject
    {
        public PrinterJob Job { get; } = job;
        public string Title { get; } = NameCleaner.JobName(job.File);
        public string Sub => string.Join("  ·  ", new[]
        {
            Job.Started.ToString("ddd MMM d, h:mm tt"),
            NameCleaner.SuffixNote(Job.File),
            Job.PrintSeconds > 0 ? Fmt.Duration(Job.PrintSeconds) : "",
            Job.FilamentGrams > 0 ? $"{Job.FilamentGrams:0} g" : Job.FilamentMm > 0 ? $"{Job.FilamentMm / 1000:0.0} m" : "",
        }.Where(s => s.Length > 0));

        public string StatusText => Job.Status switch
        {
            "completed" => "Finished",
            "cancelled" => "Cancelled",
            "in_progress" => "Printing",
            "error" or "klippy_shutdown" or "klippy_disconnect" => "Failed",
            "interrupted" => "Interrupted",
            var s => s,
        };
        public Brush StatusBrush => Job.Status switch
        {
            "completed" => Colors2.Green,
            "cancelled" or "interrupted" => Colors2.Amber,
            "in_progress" => Colors2.Blue,
            _ => Colors2.Red,
        };

        ImageSource? _picture;
        bool _canPrint;
        public ImageSource? Picture { get => _picture; set => Set(ref _picture, value); }
        public bool CanPrint { get => _canPrint; private set => Set(ref _canPrint, value); }
        public string PrintTip => Job.Exists ? "Print this file again" : "The file is no longer on the printer";

        public void Refresh(bool printerFree) => CanPrint = printerFree && Job.Exists;
    }

    public sealed class HeaterRow(string obj, string label) : ObservableObject
    {
        public string Object { get; } = obj;
        public string Label { get; } = label;
        public bool IsBed => Object == "heater_bed";
        public List<string> Presets { get; } = obj == "heater_bed"
            ? ["55", "60", "65", "70", "80", "100"]
            : ["170", "190", "200", "210", "220", "230", "240", "250", "260"];

        string _now = "—", _target = "", _entry = "";
        public string Now { get => _now; private set => Set(ref _now, value); }
        public string Target { get => _target; private set => Set(ref _target, value); }
        public string Entry { get => _entry; set => Set(ref _entry, value); }

        public void Update(System.Text.Json.Nodes.JsonObject? status)
        {
            Now = Fmt.Temp(J.Num(status?["temperature"]));
            var target = J.Num(status?["target"]) ?? 0;
            Target = target > 0 ? $"→ {target:0}°" : "off";
            if (_entry.Length == 0) Entry = IsBed ? "60" : "210";
        }
    }
}
