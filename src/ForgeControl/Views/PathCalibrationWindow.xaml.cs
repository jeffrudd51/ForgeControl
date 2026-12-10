using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Tools → Filament path calibration: drives MultiACE's own measuring session (start, feed to the toolhead sensor,
/// pull back to clear the head or hub, mark, return) and saves the three lengths for that slot in ace.cfg.
/// </summary>
public partial class PathCalibrationWindow : Window
{
    static PathCalibrationWindow? _open;

    readonly List<PrinterViewModel> _printers;
    PrinterViewModel? _p;
    int _ace, _slot, _head;
    bool _busy;
    string? _cfg;
    bool _saved;

    public static void Open()
    {
        if (_open != null) { _open.Activate(); return; }
        _open = new PathCalibrationWindow { Owner = Application.Current.MainWindow };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    PathCalibrationWindow()
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        _printers = ((App)Application.Current).Printers.Where(p => p.Ace?["calibration"] is JsonObject).ToList();
        foreach (var p in _printers) PrinterBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        if (_printers.Count == 0)
        {
            StepTitle.Text = "No printer can do this yet";
            StepText.Text = "It needs a printer with an ACE and the newer MultiACE firmware (with its calibration), online.";
        }
        // A session already running on a printer: pick that one.
        var running = _printers.FirstOrDefault(p => Cal(p) is { } c && J.Str(c["state"]) is { } s && s is not ("idle" or ""));
        PrinterBox.SelectedIndex = running != null ? _printers.IndexOf(running) : _printers.Count > 0 ? 0 : -1;
        Closed += (_, _) => { if (_p != null) _p.Changed -= OnPrinter; };
        Render(null);
    }

    static JsonObject? Cal(PrinterViewModel p) => p.Ace?["calibration"] as JsonObject;
    JsonObject? Cal() => _p == null ? null : Cal(_p);
    string State => J.Str(Cal()?["state"]) ?? "idle";
    int Session => (int)(J.Num(Cal()?["session_id"]) ?? 0);
    bool Encoder => J.Bool(Cal()?["has_decoder"]);

    void OnPrinter() => Render(null);

    // ---- picking the route --------------------------------------------------------------------------

    void Printer_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_p != null) _p.Changed -= OnPrinter;
        _p = (PrinterBox.SelectedItem as ComboBoxItem)?.Tag as PrinterViewModel;
        _cfg = null;
        if (_p == null) return;
        _p.Changed += OnPrinter;
        FillSlots();
        _ = LoadConfigAsync();
    }

    void FillSlots()
    {
        SlotBox.Items.Clear();
        if (_p == null) return;
        var c = Cal();
        var units = _p.AceUnits.Count;
        var multi = J.Str(_p.Ace?["mode"]) == "multi";
        ComboBoxItem? pick = null;
        foreach (var u in _p.AceUnits)
            foreach (var s in u.Slots)
            {
                var head = HeadFor(u.Index, s.SlotIndex, multi);
                var text = (units > 1 ? $"ACE {u.Index + 1} · " : "") + $"Slot {s.SlotIndex + 1} → T{head}  ·  {(s.IsEmpty ? "empty" : s.Unknown ? "filament, no tag" : s.Material)}";
                var item = new ComboBoxItem { Content = text, Tag = (u.Index, s.SlotIndex, head) };
                SlotBox.Items.Add(item);
                // The route of a running session, else the first slot with filament.
                if (c != null && State is not ("idle" or "") && (int)(J.Num(c["ace"]) ?? -1) == u.Index && (int)(J.Num(c["slot"]) ?? -1) == s.SlotIndex) pick = item;
                pick ??= s.IsEmpty ? null : item;
            }
        SlotBox.SelectedItem = pick ?? (SlotBox.Items.Count > 0 ? SlotBox.Items[0] : null);
    }

    /// <summary>The head a slot feeds: in multi mode slot N → T N; in head mode the head wired to that ACE.</summary>
    int HeadFor(int ace, int slot, bool multi)
    {
        if (multi) return slot;
        if (_p?.Ace?["head_ace"] is JsonObject ha)
            foreach (var (h, a) in ha)
                if ((int)(J.Num(a) ?? -1) == ace && int.TryParse(h, out var head)) return head;
        return slot;
    }

    void Slot_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SlotBox.SelectedItem is ComboBoxItem { Tag: (int a, int s, int h) }) { _ace = a; _slot = s; _head = h; }
        _saved = false;
        StatusText.Text = "";
        Render(null);
    }

    async Task LoadConfigAsync()
    {
        try { _cfg = (await _p!.MultiAce.ConfigAsync()).Content; }
        catch (Exception e) { Log.Warn("Path calibration: couldn't read ace.cfg", e); _cfg = null; }
        Render(null);
    }

    // ---- what's on screen -------------------------------------------------------------------------

    bool OurRoute => Cal() is { } c && (int)(J.Num(c["ace"]) ?? -1) == _ace && (int)(J.Num(c["slot"]) ?? -1) == _slot;

    void Render(string? status)
    {
        if (status != null) StatusText.Text = status;
        var p = _p;
        var c = Cal();
        var state = State;
        var saved = _cfg != null ? PathCalibration.Saved(_cfg, _ace, _slot) : null;
        SavedText.Text = p == null ? "" : saved is { } sv
            ? $"Saved for this slot now: load {sv.Load:0} mm, swap {sv.Swap:0} mm, retract {sv.Retract:0} mm."
            : _cfg == null ? "" : "No lengths saved for this slot yet.";

        var active = p != null && state is not ("idle" or "") && c != null;
        var mine = active && OurRoute;
        var other = active && !OurRoute && state is not ("complete" or "verified");
        PrinterBox.IsEnabled = SlotBox.IsEnabled = !(active && state is not ("complete" or "verified")) && !_busy;

        var load = J.Num(c?["load_length_mm"]);
        var retracted = J.Num(c?["commanded_retract_mm"]) ?? 0;
        var tip = J.Num(c?["tip_position_mm"]) ?? Math.Max(0, (load ?? 0) - retracted);
        var max = J.Num(c?["max_feed_mm"]) is { } mx and > 0 ? mx : load ?? 2000;
        TipBar.Maximum = Math.Max(1, max);
        TipBar.Value = Math.Clamp(tip, 0, TipBar.Maximum);
        TipText.Text = mine && state is not ("complete" or "verified") ? $"Filament tip about {tip:0} mm from the ACE" + (J.Bool(c?["toolhead_sensor"]) ? "  ·  toolhead sensor: filament" : "  ·  toolhead sensor: empty") : "";
        TipBar.Visibility = TipText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        string title, text;
        var head = $"T{_head}";
        if (p == null) { title = StepTitle.Text; text = StepText.Text; }
        else if (other)
        {
            title = "Another slot is being calibrated";
            text = $"A calibration of ACE {(int)(J.Num(c!["ace"]) ?? 0) + 1} slot {(int)(J.Num(c["slot"]) ?? 0) + 1} is open on {p.Name}. Pick that slot to carry on, or Cancel it.";
        }
        else if (!mine || state is "complete" or "verified" && _saved)
        {
            title = "1. Ready";
            text = HeadLoaded
                ? $"{head} has filament in it: it's unloaded first, so the measurement starts from an empty toolhead. Then the slot feeds until {head}'s sensor sees it."
                : $"The slot feeds until {head}'s sensor sees the filament. Nothing heats up.";
        }
        else switch (state)
        {
            case "prepared" or "feeding":
                title = "1. Feeding to the toolhead"; text = $"The ACE feeds slot {_slot + 1} until {head}'s sensor sees it. This takes a minute or so."; break;
            case "feed_paused":
                title = "1. Stopped"; text = "Feeding is stopped. Carry on, or Cancel to send it back."; break;
            case "at_sensor" or "retract_ready" or "retracting" or "feed_jogging":
                title = "2. Pull it back until it's clear";
                text = "Pull the filament back until its tip is out of the toolhead (or, with a hub, just past the hub), then Mark here. " +
                       "Without a hub, the toolhead sensor can find it for you.";
                break;
            case "swap_marked" or "returning":
                title = "3. Back to the ACE"; text = "The swap point is marked. The ACE pulls the filament back and measures the way."; break;
            case "return_paused":
                title = "3. Stopped"; text = "The way back is stopped. Carry on, or Cancel."; break;
            case "homing":
                title = "Sending it back"; text = "The filament goes back to the ACE."; break;
            case "complete" or "verified":
                title = "4. Measured"; text = "Save the lengths for this slot. The printer uses them after Klipper restarts."; break;
            default:
                title = "MultiACE is checking the route"; text = $"It's in a step of its own ({state}). Finish it on MultiACE's page, or Cancel."; break;
        }
        StepTitle.Text = title;
        StepText.Text = text;
        if (J.Str(c?["error"]) is { Length: > 0 } err && mine) { StepText.Text += "\n\n⚠ " + err; }

        var moving = state is "feeding" or "retracting" or "feed_jogging" or "returning" or "homing" or "prepared";
        var online = p?.IsOnline == true;
        var idlePrinter = online && p!.PrintState is not ("printing" or "paused");

        StartButton.Content = HeadLoaded ? $"Unload {head} and start" : "Start";
        Visible(StartButton, p != null && !other && (!mine || state is "complete" or "verified" && _saved));
        StartButton.IsEnabled = idlePrinter && !_busy && SlotLoaded;
        if (p != null && !SlotLoaded && !mine) StepText.Text += "\n\nThis slot is empty: put a spool in it first.";
        if (p != null && online && !idlePrinter) StepText.Text += "\n\nNot while a print is running.";

        Visible(JogPanel, mine && state is "at_sensor" or "retract_ready" or "retracting" or "feed_jogging");
        foreach (var b in Descendants<Button>(JogPanel)) b.IsEnabled = !moving && !_busy && online;
        Visible(ResumeButton, mine && state is "feed_paused" or "return_paused");
        Visible(StopButton, mine && moving);
        StopButton.IsEnabled = !_busy || state is "feeding" or "returning";

        var done = mine && state is "complete" or "verified";
        Visible(ResultsGrid, done);
        if (done)
        {
            var m = Measured();
            Set(LoadMeasured, m?.Load); Set(SwapMeasured, m?.Swap); Set(RetractMeasured, m?.Retract);
            var save = m is { } mm ? PathCalibration.Proposed(mm.Load, mm.Swap, mm.Retract, Encoder) : null;
            Set(LoadSave, save?.Load); Set(SwapSave, save?.Swap); Set(RetractSave, save?.Retract);
            Set(LoadNow, saved?.Load); Set(SwapNow, saved?.Swap); Set(RetractNow, saved?.Retract);
        }
        Visible(SaveButton, done && !_saved);
        SaveButton.IsEnabled = !_busy && Measured() != null;
        Visible(RestartButton, done && _saved);
        RestartButton.IsEnabled = idlePrinter && !_busy;
        var next = NextSlot();
        NextButton.Content = next is { } n ? $"Next: slot {n.Slot + 1}" : "";
        Visible(NextButton, done && _saved && next != null);
        Visible(CancelButton, (mine || other) && state is not ("complete" or "verified" or "homing"));
        CancelButton.IsEnabled = !_busy || moving;
    }

    PathLengths? Measured()
    {
        var c = Cal();
        if (J.Num(c?["load_length_mm"]) is not { } load || J.Num(c?["swap_retract_length_mm"]) is not { } swap || J.Num(c?["retract_length_mm"]) is not { } retract) return null;
        return new PathLengths(load, swap, retract);
    }

    bool HeadLoaded => _p?.Ace?["head_source"]?[_head.ToString()] is JsonObject;
    bool SlotLoaded => (J.Num(J.At((_p?.Ace?["aces"] as JsonArray)?.ElementAtOrDefault(_ace)?["gate_status"], _slot)) ?? 0) != 0;

    (int Ace, int Slot)? NextSlot()
    {
        if (_p == null || _ace >= _p.AceUnits.Count) return null;
        var slots = _p.AceUnits[_ace].Slots;
        for (var s = _slot + 1; s < slots.Count; s++) if (!slots[s].IsEmpty) return (_ace, s);
        return null;
    }

    static void Set(TextBlock t, double? v) => t.Text = v is { } x ? $"{x:0} mm" : "—";
    static void Visible(UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    // ---- the steps --------------------------------------------------------------------------------

    async Task Run(string doing, Func<Task> step)
    {
        _busy = true;
        Render(doing);
        try { await step(); Render(""); }
        catch (Exception e) { Log.Warn($"Path calibration: {doing}", e); Render("⚠ " + e.Message); }
        finally { _busy = false; await _p!.RefreshAceAsync(); Render(null); }
    }

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_p == null) return;
        _saved = false;
        await Run("Starting…", async () =>
        {
            var p = _p;
            if (HeadLoaded)
            {
                Render($"Unloading T{_head} first…");
                await p.MultiAce.MacroAsync("ACE_UNLOAD_HEAD", new Dictionary<string, object>
                    { ["HEAD"] = _head, ["ACE"] = _ace, ["SLOT"] = _slot, ["CALIBRATION_PREPARE"] = 1 });
                await p.RefreshAceAsync();
                if (HeadLoaded) throw new MoonrakerException($"T{_head} still shows filament. Unload it, then Start again.");
            }
            // A finished session of another (or this) route is cleared first.
            if (State is "complete" or "verified") await p.MultiAce.CalibrationActionAsync("reset", Session);
            await p.MultiAce.CalibrationStartAsync(_ace, _slot, _head);
            await p.RefreshAceAsync();
            await p.MultiAce.CalibrationActionAsync("feed", Session);
            Log.Info($"Path calibration: {p.Name} ACE {_ace + 1} slot {_slot + 1} → T{_head} started");
        });
    }

    async void Jog_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string t } || !double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var mm)) return;
        await Run(mm < 0 ? $"Pulling back {-mm:0} mm…" : $"Feeding {mm:0} mm…", async () =>
        {
            await _p!.MultiAce.CalibrationActionAsync(mm < 0 ? "retract" : "feed_jog", Session, Math.Abs(mm));
            await WaitStillAsync();
        });
    }

    /// <summary>Pulls back 10 mm at a time until the toolhead sensor reads empty, then 20 mm more (no hub on the way).</summary>
    async void Sensor_Click(object sender, RoutedEventArgs e)
    {
        await Run("Pulling back until the toolhead sensor is empty…", async () =>
        {
            for (var i = 0; i < 40 && J.Bool(Cal()?["toolhead_sensor"]); i++)
            {
                await _p!.MultiAce.CalibrationActionAsync("retract", Session, 10);
                await WaitStillAsync();
            }
            if (J.Bool(Cal()?["toolhead_sensor"])) throw new MoonrakerException("The toolhead sensor still sees filament after 400 mm. Pull back by hand with the buttons.");
            for (var i = 0; i < 2; i++)
            {
                await _p!.MultiAce.CalibrationActionAsync("retract", Session, 10);
                await WaitStillAsync();
            }
        });
        Render("Clear of the toolhead, with 20 mm to spare. Mark here if that looks right.");
    }

    async void Mark_Click(object sender, RoutedEventArgs e) =>
        await Run("Marking and pulling back to the ACE…", async () =>
        {
            await _p!.MultiAce.CalibrationActionAsync("mark_swap", Session);
            await _p.RefreshAceAsync();
            await _p.MultiAce.CalibrationActionAsync("return_park", Session);
        });

    async void Stop_Click(object sender, RoutedEventArgs e) =>
        await Run("Stopping…", () => _p!.MultiAce.CalibrationActionAsync("stop", Session));

    async void Resume_Click(object sender, RoutedEventArgs e) =>
        await Run("Carrying on…", () => _p!.GcodeAsync("ACE_CALIBRATION_RESUME"));

    async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (Ask.Show(this, "Cancel the calibration? The filament goes back to the ACE and nothing is saved.", "Cancel calibration",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await Run("Sending the filament back…", async () =>
        {
            var p = _p!;
            if (State is "feeding" or "retracting" or "feed_jogging" or "returning")
            {
                await p.MultiAce.CalibrationActionAsync("stop", Session);
                await WaitStillAsync();
            }
            var c = Cal();
            var out_ = (J.Num(c?["tip_position_mm"]) ?? 0) > 0 || J.Num(c?["load_length_mm"]) is > 0;
            if (out_ && State is not ("complete" or "verified" or "idle"))
            {
                await p.GcodeAsync("ACE_CALIBRATION_HOME", timeoutSeconds: 10 * 60);
                await WaitStillAsync(600);
            }
            await p.GcodeAsync("ACE_CALIBRATION_CANCEL");
            await p.RefreshAceAsync();
            if (State is not ("idle" or "")) await p.GcodeAsync("ACE_CALIBRATION_RESET");
            Log.Info($"Path calibration: {p.Name} cancelled");
        });
    }

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Measured() is not { } m || _p == null) return;
        var v = PathCalibration.Proposed(m.Load, m.Swap, m.Retract, Encoder);
        await Run("Saving…", async () =>
        {
            var (content, sha1) = await _p.MultiAce.ConfigAsync();
            var after = PathCalibration.WithLengths(content, _ace, _slot, v);
            await _p.MultiAce.PutConfigAsync(after, sha1);
            _cfg = after;
            _saved = true;
            Log.Info($"Path calibration: {_p.Name} ACE {_ace + 1} slot {_slot + 1} saved load {v.Load} swap {v.Swap} retract {v.Retract}");
        });
        if (_saved) Render($"Saved for slot {_slot + 1}. Restart Klipper (when you're done with all slots) so the printer uses them.");
    }

    async void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (_p == null) return;
        await Run("Restarting Klipper…", () => _p.GcodeAsync("RESTART"));
        Render($"{_p.Name} is restarting Klipper; it's back in a few seconds with the new lengths.");
    }

    void Next_Click(object sender, RoutedEventArgs e)
    {
        if (NextSlot() is not { } n) return;
        foreach (ComboBoxItem item in SlotBox.Items)
            if (item.Tag is (int a, int s, int _) && a == n.Ace && s == n.Slot) { SlotBox.SelectedItem = item; break; }
    }

    /// <summary>Waits until the ACE has stopped moving (the session reports the move done).</summary>
    async Task WaitStillAsync(int seconds = 120)
    {
        var until = DateTime.Now.AddSeconds(seconds);
        await Task.Delay(400);
        while (DateTime.Now < until)
        {
            await _p!.RefreshAceAsync();
            if (State is not ("feeding" or "retracting" or "feed_jogging" or "returning" or "homing" or "prepared")) return;
            await Task.Delay(400);
        }
    }
}
