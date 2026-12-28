using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>An ACE unit's dryer: start/stop a run, and the auto-dry (humidity) settings, with MultiACE's own commands. On a U1
/// also a spool on the bed (<see cref="BedDryer"/>), which is all there is without an ACE (ace -1).</summary>
public partial class DryerWindow : Window
{
    static readonly Dictionary<(PrinterViewModel, int), DryerWindow> OpenWindows = new();
    static readonly int[] Temps = { 40, 45, 50, 55, 60, 65, 70 };
    static readonly int[] Hours = { 1, 2, 3, 4, 6, 8, 10 };

    // field → (auto_dry key, min, max)
    static readonly Dictionary<string, (string Key, int Min, int Max)> Limits = new()
    {
        ["RH_START"] = ("rh_start", 5, 95),
        ["RH_END"] = ("rh_end", 1, 94),
        ["TEMP"] = ("temp", 35, 80),
        ["ADD_TIME"] = ("add_time", 0, 600),
    };

    readonly PrinterViewModel _p;
    readonly int _ace;
    bool _busy;
    readonly HashSet<string> _pending = new();   // fields sent but not yet reported back

    public static void Open(PrinterViewModel p, int ace)
    {
        if (OpenWindows.TryGetValue((p, ace), out var w)) { w.Activate(); return; }
        w = new DryerWindow(p, ace) { Owner = Application.Current.MainWindow };
        OpenWindows[(p, ace)] = w;
        w.Closed += (_, _) => OpenWindows.Remove((p, ace));
        w.Show();
    }

    internal DryerWindow(PrinterViewModel p, int ace)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _p = p;
        _ace = ace;
        Title = $"{p.Name} · {(ace < 0 ? "dry a spool" : "ACE dryer")}";
        AcePart.Visibility = ace < 0 ? Visibility.Collapsed : Visibility.Visible;
        BedPart.Visibility = p.IsU1 ? Visibility.Visible : Visibility.Collapsed;
        BedTemp.ItemsSource = BedTemps.Select(t => $"{t} °C").ToList();
        BedHours.ItemsSource = BedHourChoices.Select(h => $"{h} h").ToList();
        BedMaterial.ItemsSource = new[] { "PLA", "PETG", "ABS", "ASA", "TPU", "PA", "PC", "PVA" };
        BedMaterial.SelectedIndex = 0;

        TempBox.ItemsSource = Temps.Select(t => $"{t} °C").ToList();
        HoursBox.ItemsSource = Hours.Select(h => $"{h} h").ToList();
        TempBox.SelectedIndex = Math.Max(0, Array.IndexOf(Temps, Nearest(Temps, App.Settings.DryTemp)));
        HoursBox.SelectedIndex = Math.Max(0, Array.IndexOf(Hours, Nearest(Hours, App.Settings.DryHours)));

        Refresh(fillFields: true);
        p.Changed += OnChanged;
        Closed += (_, _) => p.Changed -= OnChanged;
    }

    static int Nearest(int[] list, int v) => list.OrderBy(x => Math.Abs(x - v)).First();

    static readonly int[] BedTemps = { 35, 40, 45, 50, 55, 60, 65, 70 }, BedHourChoices = { 2, 4, 6, 8, 10, 12 };

    /// <summary>A filament fills in how to dry it on a bed.</summary>
    void BedMaterial_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BedMaterial.SelectedItem is not string m) return;
        var (temp, hours) = BedDryer.Advise(m);
        BedTemp.SelectedIndex = Array.IndexOf(BedTemps, Nearest(BedTemps, temp));
        BedHours.SelectedIndex = Array.IndexOf(BedHourChoices, Nearest(BedHourChoices, hours));
    }

    void BedReady_Click(object sender, RoutedEventArgs e) => RefreshBed();

    void RefreshBed()
    {
        var on = _p.BedDrying;
        BedState.Text = _p.BedDryText;
        BedState.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        BedSetup.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        BedGo.Content = on ? "Stop drying" : "Heat the bed";
        BedGo.IsEnabled = !_busy && (on || (_p.CanStartPrint && BedReady.IsChecked == true));
    }

    async void BedGo_Click(object sender, RoutedEventArgs e)
    {
        var on = _p.BedDrying;
        var (temp, hours) = on ? (0, 0) : (BedTemps[Math.Max(0, BedTemp.SelectedIndex)], BedHourChoices[Math.Max(0, BedHours.SelectedIndex)]);
        _busy = true; Refresh(false);
        try
        {
            if (App.Settings.IsClient)
            {
                if (!AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.1.0-alpha.88"))
                    throw new InvalidOperationException($"{App.Settings.HubName ?? "The server"} runs an older ForgeControl that can't do this. Update it first.");
                await HubClient.BedDryAsync(_p.Name, temp, hours);
                App.SyncPendingSoon();
            }
            else if (on) await App.BedDry.StopAsync(_p.Name);
            else await App.BedDry.StartAsync(_p.Name, temp, hours);
            BedReady.IsChecked = false;
            Status(on ? "Stopped: the bed is off." : $"The bed heats to {temp} °C for {hours} h.");
        }
        catch (Exception ex) { Status("Bed: " + PlainError.Text(ex), true); }
        finally { _busy = false; Refresh(false); }
    }

    void OnChanged() => Refresh(fillFields: false);

    JsonObject? Unit => (_p.Ace?["aces"] as JsonArray)?.ElementAtOrDefault(_ace) as JsonObject;

    void Refresh(bool fillFields)
    {
        RefreshBed();
        if (_ace < 0) { HeaderTitle.Text = _p.Name; return; }
        var u = Unit;
        var model = J.Str(u?["model"]) ?? "ACE";
        HeaderTitle.Text = $"{model}{((_p.Ace?["aces"] as JsonArray)?.Count > 1 ? $" #{_ace + 1}" : "")} · {_p.Name}";
        var temp = J.Num(u?["temp"]);
        var rh = J.Num(u?["humidity_effective"]) ?? J.Num(u?["humidity"]);
        Climate.Text = $"Inside the ACE: {(temp is { } t ? $"{t:0} °C" : "—")}  ·  {(rh is { } h ? $"{h:0}% humidity" : "humidity —")}";

        var d = u?["dryer_status"] as JsonObject ?? u?["dryer"] as JsonObject;
        var status = J.Str(d?["status"]) ?? "stop";
        var drying = status is not ("stop" or "idle" or "");
        var autoRun = J.Bool(u?["auto_dry_running"]);
        var left = J.Num(d?["remain_time"]) ?? 0;
        var total = J.Num(d?["duration"]) ?? 0;
        var target = J.Num(d?["target_temp"]);
        var ad = u?["auto_dry"] as JsonObject;

        DryState.Text = autoRun ? $"Auto-drying at {Fmt.Temp(target ?? J.Num(ad?["temp"]))} until {J.Num(ad?["rh_end"]):0}% humidity"
                      : drying ? $"Drying at {Fmt.Temp(target)} · {Fmt.Duration(left)} left"
                      : "Not drying";
        DryProgress.Visibility = drying && !autoRun && total > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (total > 0) DryProgress.Value = Math.Clamp(1 - left / total, 0, 1);

        GoButton.Content = drying ? "Stop drying" : "Start drying";
        GoButton.Style = drying ? null : (Style)FindResource("AccentButtonStyle");
        GoButton.IsEnabled = _p.IsOnline && !_busy && u != null;
        TempBox.IsEnabled = HoursBox.IsEnabled = !drying && !_busy;

        // Auto-dry settings: don't overwrite a box you're typing in, or one still waiting for the printer.
        var enabled = J.Bool(ad?["enabled"]);
        if (fillFields || !_pending.Contains("ENABLE")) AutoOn.IsChecked = enabled;
        if (_pending.Contains("ENABLE") && AutoOn.IsChecked == enabled) _pending.Remove("ENABLE");
        AutoOn.IsEnabled = _p.IsOnline && ad != null;
        AutoFields.IsEnabled = AutoOn.IsChecked == true && AutoOn.IsEnabled;
        foreach (var box in new[] { RhStart, RhEnd, AutoTemp, AddTime })
        {
            var field = (string)box.Tag;
            var live = J.Num(ad?[Limits[field].Key]);
            var shown = live is { } v ? v.ToString("0", CultureInfo.InvariantCulture) : "";
            if (_pending.Contains(field)) { if (box.Text == shown) _pending.Remove(field); else continue; }
            if (fillFields || !box.IsKeyboardFocusWithin) box.Text = shown;
        }

        // What's loaded here, and how to dry it.
        _advice = _ace < _p.AceUnits.Count
            ? DryingGuide.Advise(_p.AceUnits[_ace].Slots.Where(s => !s.IsEmpty && !s.Unknown).Select(s => s.Material))
            : null;
        AdviceBox.Visibility = _advice != null ? Visibility.Visible : Visibility.Collapsed;
        if (_advice is { } a)
            AdviceText.Text = $"Loaded: {string.Join(", ", a.Materials)}. Dry at {a.Temp} °C for {a.Hours} h" +
                              (a.LimitedBy != null ? $" ({a.LimitedBy} can't go hotter without softening)." : ".");
        UseAdvice.IsEnabled = !drying && !_busy;

        var printing = _p.PrintState is "printing" or "paused";
        AutoNote.Text = !_p.IsOnline ? "The printer is offline: its auto-dry settings show when it's back."
            : printing && enabled && rh >= (J.Num(ad?["rh_start"]) ?? 999) && !autoRun
            ? "MultiACE holds auto-dry during a print; it starts when the print ends."
            : "Auto-dry starts when the humidity reaches the start level and stops at the stop level, plus the extra time.";
    }

    DryingAdvice? _advice;

    /// <summary>Puts the suggestion in the boxes (and auto-dry's temperature, when auto-dry is on). Nothing starts.</summary>
    async void UseAdvice_Click(object sender, RoutedEventArgs e)
    {
        if (_advice is not { } a) return;
        TempBox.SelectedIndex = Math.Max(0, Array.IndexOf(Temps, Nearest(Temps, a.Temp)));
        HoursBox.SelectedIndex = Math.Max(0, Array.IndexOf(Hours, Nearest(Hours, a.Hours)));
        if (AutoOn.IsChecked == true && J.Num((Unit?["auto_dry"] as JsonObject)?["temp"]) is var t && (t == null || Math.Abs(t.Value - a.Temp) > 0.5))
        {
            _pending.Add("TEMP");
            AutoTemp.Text = a.Temp.ToString(CultureInfo.InvariantCulture);
            if (!await SetAutoAsync("TEMP", a.Temp)) _pending.Remove("TEMP");
            Status($"Set: {a.Temp} °C for {a.Hours} h, and auto-dry at {a.Temp} °C. Press Start drying to dry now.");
        }
        else Status($"Set: {a.Temp} °C for {a.Hours} h. Press Start drying to dry now.");
    }

    void Status(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error ? Colors2.Red : (Brush)FindResource("TextFillColorSecondaryBrush");
    }

    async void Go_Click(object sender, RoutedEventArgs e)
    {
        var d = Unit?["dryer_status"] as JsonObject ?? Unit?["dryer"] as JsonObject;
        var drying = (J.Str(d?["status"]) ?? "stop") is not ("stop" or "idle" or "");
        _busy = true; Refresh(false);
        try
        {
            if (drying)
            {
                Status("Stopping…");
                await _p.MultiAce.MacroAsync("ACE_STOP_DRYING", new Dictionary<string, object> { ["ACE"] = _ace });
                Status("Stopped.");
            }
            else
            {
                var temp = Temps[Math.Max(0, TempBox.SelectedIndex)];
                var hours = Hours[Math.Max(0, HoursBox.SelectedIndex)];
                Status($"Starting {temp} °C for {hours} h…");
                await _p.MultiAce.MacroAsync("ACE_DRY", new Dictionary<string, object> { ["ACE"] = _ace, ["TEMP"] = temp, ["DURATION"] = hours * 60 });
                App.Settings.DryTemp = temp;
                App.Settings.DryHours = hours;
                App.Settings.Save();
                Status($"Drying at {temp} °C for {hours} h.");
            }
        }
        catch (Exception ex) { Status("Dryer: " + PlainError.Text(ex), true); }
        finally { _busy = false; Refresh(false); }
    }

    async void AutoOn_Click(object sender, RoutedEventArgs e)
    {
        var want = AutoOn.IsChecked == true;
        _pending.Add("ENABLE");
        if (!await SetAutoAsync("ENABLE", want ? 1 : 0)) { _pending.Remove("ENABLE"); AutoOn.IsChecked = !want; }
        Refresh(false);
    }

    void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Field_Commit(sender, e);
    }

    async void Field_Commit(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        var field = (string)box.Tag;
        var (key, min, max) = Limits[field];
        var live = J.Num((Unit?["auto_dry"] as JsonObject)?[key]);
        if (!int.TryParse(box.Text.Trim(), out var v))
        {
            box.Text = live is { } l ? l.ToString("0", CultureInfo.InvariantCulture) : "";
            return;
        }
        if (live is { } same && Math.Abs(same - v) < 0.5) return;
        if (v < min || v > max) { Status($"{field.Replace('_', ' ').ToLowerInvariant()} must be {min}–{max}.", true); return; }
        var start = field == "RH_START" ? v : J.Num((Unit?["auto_dry"] as JsonObject)?["rh_start"]) ?? 95;
        var end = field == "RH_END" ? v : J.Num((Unit?["auto_dry"] as JsonObject)?["rh_end"]) ?? 0;
        if (end >= start) { Status("The stop level has to be below the start level.", true); return; }

        _pending.Add(field);
        if (!await SetAutoAsync(field, v)) _pending.Remove(field);
        Refresh(false);
    }

    /// <summary>One setting per call; MultiACE merges it into the stored ones.</summary>
    async Task<bool> SetAutoAsync(string field, int value)
    {
        try
        {
            await _p.MultiAce.MacroAsync("ACE_SET_AUTO_DRY", new Dictionary<string, object> { ["ACE"] = _ace, [field] = value });
            Status("Saved.");
            return true;
        }
        catch (Exception ex)
        {
            Status("Auto-dry: " + PlainError.Text(ex), true);
            return false;
        }
    }
}
