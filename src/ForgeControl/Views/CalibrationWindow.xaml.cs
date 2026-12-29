using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Filament calibration, in three steps: pick the printer, toolhead, preset and test; make and print the test; then
/// say which part came out best, and the value goes into the preset.
/// </summary>
public partial class CalibrationWindow : Window
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly IList<PrinterViewModel> _printers = ((App)Application.Current).Printers;
    CalibrationJob? _job;
    CalibrationKind _kind = Calibration.Order[0];
    CancellationTokenSource? _cts;
    readonly Dictionary<CalibrationKind, RadioButton> _radios = new();
    readonly Dictionary<CalibrationKind, System.Windows.Documents.Run> _doneMarks = new();

    public CalibrationWindow(CalibrationJob? job = null)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 20;   // taller than the screen: it scrolls
        TestList.Children.Add(new TextBlock
        {
            Text = "Best done in this order: each one builds on the ones before it. A tick means its result is already in this preset.",
            Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        for (var i = 0; i < Calibration.Order.Length; i++)
        {
            var k = Calibration.Order[i];
            var title = $"{i + 1}. " + k switch
            {
                CalibrationKind.Flow => "Flow ratio",
                CalibrationKind.FlowFine => "Flow ratio, fine",
                CalibrationKind.Cooling => "Cooling fan",
                CalibrationKind.PressureAdvance => "Pressure advance",
                CalibrationKind.Temperature => "Temperature tower",
                CalibrationKind.Retraction => "Retraction (stringing)",
                CalibrationKind.Ironing => "Ironing",
                CalibrationKind.ZOffset => "First layer (Z offset)",
                _ => "Max flow (how fast it can melt)",
            };
            var panel = new StackPanel();
            var head = new TextBlock { FontWeight = FontWeights.SemiBold };
            head.Inlines.Add(new System.Windows.Documents.Run(title));
            var done = new System.Windows.Documents.Run { Foreground = Colors2.Green, FontWeight = FontWeights.Normal };
            head.Inlines.Add(done);
            _doneMarks[k] = done;
            panel.Children.Add(head);
            panel.Children.Add(new TextBlock { Text = Calibration.Describe(k), Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap });
            var radio = new RadioButton { Content = panel, GroupName = "Test", Tag = k, Margin = new Thickness(0, 0, 0, 10), IsChecked = k == _kind };
            radio.Checked += (_, _) => { _kind = k; ShowOptions(); };
            _radios[k] = radio;
            TestList.Children.Add(radio);
        }
        foreach (var p in _printers) PrinterBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });

        if (job != null) { _job = job; _kind = job.Kind; ShowJob(); }
        else
        {
            PrinterBox.SelectedIndex = _printers.Count > 0 ? 0 : -1;
            ShowOptions();
            if (_printers.Count == 0) Note(SetupNote, "Add a printer first (⚙ Settings → Printers).", Colors2.Amber);
        }
        Closed += (_, _) => _cts?.Cancel();
    }

    /// <summary>From the calibration wizard, for one of ForgeControl's own tests: the printer, head, preset and test already picked.</summary>
    public CalibrationWindow(PrinterViewModel printer, int head, string preset, CalibrationKind kind) : this(null)
    {
        PrinterBox.SelectedItem = PrinterBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag == printer);
        HeadBox.SelectedItem = HeadBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is int h && h == head);
        if (PresetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == preset) is { } item) PresetBox.SelectedItem = item;
        _radios[kind].IsChecked = true;
    }

    PrinterViewModel? Printer => (PrinterBox.SelectedItem as ComboBoxItem)?.Tag as PrinterViewModel;
    int Head => HeadBox.SelectedItem is ComboBoxItem { Tag: int h } ? h : 0;
    string? Preset => (PresetBox.SelectedItem as ComboBoxItem)?.Tag as string;

    // ---- step 1 ----------------------------------------------------------------------------------

    void Printer_Changed(object sender, SelectionChangedEventArgs e)
    {
        HeadBox.Items.Clear();
        if (Printer is not { } p) return;
        var heads = p.Tools.Count > 0 ? p.Tools.Count : 4;
        for (var h = 0; h < heads; h++)
            HeadBox.Items.Add(new ComboBoxItem { Content = $"T{h} · {FilamentCheck.LoadedFor(p, h).Text}", Tag = h });
        HeadBox.SelectedIndex = 0;
    }

    void Head_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Printer is not { } p || HeadBox.SelectedIndex < 0) return;
        var loaded = FilamentCheck.LoadedFor(p, Head);
        var choices = ProjectConverter.Filaments();
        PresetBox.Items.Clear();
        foreach (var n in choices) PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
        var best = FilamentPicks.PresetFor(loaded);
        PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == best) ?? (PresetBox.Items.Count > 0 ? PresetBox.Items[0] : null);
        Check();
    }

    void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        ShowDone();
        ShowOptions();
        Check();
    }

    /// <summary>Ticks the tests already saved into this preset, and picks the first one still to do.</summary>
    void ShowDone()
    {
        if (Preset is not { } preset || _job != null) return;
        var done = Calibration.DoneFor(preset);
        // The first-layer height belongs to the printer, not the filament: done once for that printer's profile.
        done.Remove(CalibrationKind.ZOffset);
        if (Printer is { } p && Calibration.Jobs().Where(j => j.Kind == CalibrationKind.ZOffset && j.Saved != null && j.Printer == p.Name)
                                   .Select(j => j.Saved!.Value).DefaultIfEmpty().Max() is var z && z != default)
            done[CalibrationKind.ZOffset] = z;
        foreach (var (k, mark) in _doneMarks)
            mark.Text = done.TryGetValue(k, out var when) ? $"   ✓ saved {when:MMM d}" : "";
        var next = Calibration.Order.FirstOrDefault(k => !done.ContainsKey(k), Calibration.Order[0]);
        _radios[next].IsChecked = true;
    }

    void ShowOptions()
    {
        TempOptions.Visibility = _kind == CalibrationKind.Temperature ? Visibility.Visible : Visibility.Collapsed;
        FlowOptions.Visibility = _kind == CalibrationKind.MaxFlow ? Visibility.Visible : Visibility.Collapsed;
        if (Preset is not { } preset) return;
        try
        {
            var flat = SlicerProfiles.Flatten("filament", preset);
            var temp = (int)(double.TryParse((flat["nozzle_temperature"] as System.Text.Json.Nodes.JsonArray)?.FirstOrDefault()?.ToString()
                                             ?? flat["nozzle_temperature"]?.ToString(), NumberStyles.Float, Inv, out var t) ? t : 210);
            var temps = Calibration.TowerTemps(temp);
            TempFrom.Text = temps[0].ToString(Inv);
            TempTo.Text = temps[^1].ToString(Inv);
            var (from, to) = Calibration.FlowRange(ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(preset)),
                                                   ProjectConverter.FeaturesOf(preset).Contains("High Speed"));
            FlowFrom.Text = from.ToString(Inv);
            FlowTo.Text = Math.Min(to, Math.Floor(MaxSpeed * 0.07)).ToString(Inv);
        }
        catch { /* filled in when the test is made */ }
    }

    double MaxSpeed => Printer?.Status("toolhead")?["max_velocity"] is { } v && double.TryParse(v.ToString(), NumberStyles.Float, Inv, out var s) && s > 0 ? s : 500;

    /// <summary>What's in the way of this test, or null.</summary>
    string? Problem(bool forPrint)
    {
        if (Printer is not { } p) return "Pick a printer.";
        if (!p.Features.Calibration) return "This printer doesn't offer that.";
        if (Preset is not { } preset) return "Pick the slicer preset for this spool.";
        var loaded = FilamentCheck.LoadedFor(p, Head);
        if (loaded.Empty) return $"T{Head} has no filament loaded. Load the spool you want to test first.";
        var want = ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(preset));
        if (ProjectConverter.MaterialOf(loaded.Type) != want)
            return $"T{Head} has {loaded.Type} loaded, but {SlicerProfiles.Pretty(preset)} is {want}. Pick its preset or load that spool.";
        if (forPrint && !p.CanStartPrint) return $"{p.Name} is busy ({p.StatusText}). It can print the test when it's free.";
        return null;
    }

    void Check()
    {
        var problem = Problem(false);
        if (problem != null) Note(SetupNote, problem, Colors2.Amber);
        else SetupNote.Text = "";
    }

    async void Make_Click(object sender, RoutedEventArgs e)
    {
        if (Problem(false) is { } problem) { Note(SetupNote, problem, Colors2.Amber); return; }
        var p = Printer!;
        List<int>? temps = null;
        (double, double)? range = null;
        if (_kind == CalibrationKind.Temperature)
        {
            if (!int.TryParse(TempFrom.Text, out var hi) || !int.TryParse(TempTo.Text, out var lo) || hi <= lo || hi - lo > 60 || lo < 150 || hi > 320)
            { Note(SetupNote, "Give the temperatures as two whole numbers, the hotter first, up to 60 °C apart.", Colors2.Amber); return; }
            temps = new List<int>();
            for (var t = hi; t >= lo; t -= 5) temps.Add(t);
        }
        if (_kind == CalibrationKind.MaxFlow)
        {
            if (!double.TryParse(FlowFrom.Text, NumberStyles.Float, Inv, out var a) || !double.TryParse(FlowTo.Text, NumberStyles.Float, Inv, out var b) || a <= 0 || b <= a)
            { Note(SetupNote, "Give the flow as two numbers, the lower first (mm³/s).", Colors2.Amber); return; }
            range = (a, b);
        }
        MakeButton.IsEnabled = false;
        _cts = new CancellationTokenSource();
        try
        {
            var machine = Calibration.MachineFor(p);
            var status = new Progress<string>(s => Note(SetupNote, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            _job = await Calibration.PrepareAsync(_kind, p.Name, machine, Head, p.Tools.Count, FilamentCheck.LoadedFor(p, Head).Text,
                                                  Preset!, temps, range, status, _cts.Token, MaxSpeed, p.SpoolPaFor(Head), NozzleSetup.Of(p));
            if (p.SpoolIdFor(Head) is { } spool && p.NozzleKey is { } nozzle)
            {
                _job.SpoolId = spool;
                _job.NozzleKey = nozzle;
                Calibration.Save(_job);
            }
            ShowJob();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warn("Calibration: couldn't make the test print", ex);
            Note(SetupNote, PlainError.Text(ex), Colors2.Red);
        }
        finally { MakeButton.IsEnabled = true; }
    }

    // ---- step 2 ----------------------------------------------------------------------------------

    void ShowJob()
    {
        var j = _job!;
        SetupPanel.Visibility = Visibility.Collapsed;
        HeaderTitle.Text = $"{j.Title} test · {SlicerProfiles.Pretty(j.Filament)}";
        if (j.Printed != null) { ShowResult(); return; }
        ReadyPanel.Visibility = Visibility.Visible;
        ResultPanel.Visibility = Visibility.Collapsed;
        ReadyTitle.Text = "Ready to print";
        ReadyDetail.Text = $"On {j.Printer} T{j.Head} ({j.Spool}) · about {Minutes(j.Minutes)} · {j.Grams:0.#} g of filament";
        ReadyHow.Text = What(j) + "\n\nTake the print off the plate when it's done, then come back here (Tools → Test prints) to say what you see.";
        PrintButton.Content = $"Print on {j.Printer}";
        BackButton.Visibility = _printers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshPrint();
    }

    PrinterViewModel? JobPrinter => _job == null ? null : _printers.FirstOrDefault(p => p.Name == _job.Printer);

    void RefreshPrint()
    {
        var p = JobPrinter;
        string? problem = p == null ? $"{_job!.Printer} isn't one of this PC's printers any more."
            : !System.IO.File.Exists(_job!.Gcode) ? "The test print's file is gone (they're kept a week): make it again."
            : FilamentCheck.LoadedFor(p, _job.Head) is { Empty: true } ? $"T{_job.Head} has no filament loaded."
            : !p.CanStartPrint ? $"{p.Name} is busy ({p.StatusText}). Print when it's free." : null;
        PrintButton.IsEnabled = problem == null;
        if (problem != null) Note(ReadyNote, problem, Colors2.Amber); else ReadyNote.Text = "";
    }

    async void Print_Click(object sender, RoutedEventArgs e)
    {
        RefreshPrint();
        if (!PrintButton.IsEnabled || JobPrinter is not { } p) return;
        PrintButton.IsEnabled = false;
        BackButton.IsEnabled = false;
        UploadProgress.Visibility = Visibility.Visible;
        try
        {
            var status = new Progress<string>(s => Note(ReadyNote, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            // The pressure advance test sets its own value every layer: the spool's mustn't replace it.
            await PrintService.StartAsync(p, _job!.Gcode, status, new Progress<double>(v => UploadProgress.Value = v),
                                          spoolPa: _job.Kind != CalibrationKind.PressureAdvance, calibration: true);
            _job.Printed = DateTime.Now;
            Calibration.Save(_job);
            (Application.Current.MainWindow as MainWindow)?.ScrollTo(p.Name);   // the Printers tab, to watch it
            ShowResult();
            Note(ResultNote, $"Printing on {p.Name} now (about {Minutes(_job.Minutes)}). Enter the result when it's done: you can close this and come back from Tools → Test prints.",
                 Colors2.Green);
        }
        catch (Exception ex)
        {
            Note(ReadyNote, $"It didn't start: {PlainError.Text(ex)}", Colors2.Red);
            PrintButton.IsEnabled = true;
        }
        finally
        {
            BackButton.IsEnabled = true;
            UploadProgress.Visibility = Visibility.Collapsed;
        }
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        ReadyPanel.Visibility = Visibility.Collapsed;
        SetupPanel.Visibility = Visibility.Visible;
        HeaderTitle.Text = "Calibration test";
        if (PrinterBox.SelectedIndex < 0 && _printers.Count > 0) PrinterBox.SelectedIndex = 0;
    }

    // ---- step 3 ----------------------------------------------------------------------------------

    void ShowResult()
    {
        var j = _job!;
        ReadyPanel.Visibility = Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Visible;
        ResultTitle.Text = "What do you see?";
        ResultDetail.Text = $"{j.Printer} T{j.Head} ({j.Spool}){(j.Printed is { } t ? $", printed {t:MMM d, h:mm tt}" : "")}";
        ResultHow.Text = What(j);
        ResultPick.Items.Clear();
        ResultPick.Visibility = ResultHeight.Visibility = ResultUnit.Visibility = Visibility.Collapsed;
        switch (j.Kind)
        {
            case CalibrationKind.Flow or CalibrationKind.FlowFine:
                ResultLabel.Text = "Smoothest patch";
                for (var i = 1; i <= j.Factors.Count; i++)
                    ResultPick.Items.Add(new ComboBoxItem
                    {
                        Content = $"{i}  ({(j.Factors[i - 1] - 1) * 100:+0.#;−0.#;0}%, flow {Calibration.FlowFor(j, i).ToString("0.###", Inv)})", Tag = i,
                    });
                ResultPick.Visibility = Visibility.Visible;
                break;
            case CalibrationKind.Cooling:
                ResultLabel.Text = "Best block";
                for (var i = 0; i < j.Fans.Count; i++)
                    ResultPick.Items.Add(new ComboBoxItem { Content = $"{j.Fans[i].Percent}% fan{(i == 0 ? "  (bottom)" : i == j.Fans.Count - 1 ? "  (top)" : "")}", Tag = i });
                ResultPick.Visibility = Visibility.Visible;
                break;
            case CalibrationKind.PressureAdvance or CalibrationKind.MaxFlow when j.Marks.Count > 0:
                ResultLabel.Text = j.Kind == CalibrationKind.PressureAdvance ? "Sharpest corners at" : "First goes bad at";
                // Each number, and halfway between neighbours.
                var step = j.Marks.Count > 1 ? (j.Marks[1] - j.Marks[0]) / 2 : 2.5;
                for (var h = j.Marks[0] - step; h <= j.Marks[^1] + step + 0.01; h += step)
                {
                    if (h <= 0) continue;
                    var at = j.Marks.FirstOrDefault(m => Math.Abs(m - h) < 0.01);
                    var below = j.Marks.LastOrDefault(m => m < h - 0.01);
                    var above = j.Marks.FirstOrDefault(m => m > h + 0.01);
                    var where = at > 0 ? $"the {at:0} mark"
                        : below > 0 && above > 0 ? $"between {below:0} and {above:0}"
                        : below > 0 ? $"above {below:0}" : $"below {above:0}";
                    var value = j.Kind == CalibrationKind.PressureAdvance
                        ? $"pressure advance {Calibration.ValueAt(j, h).ToString("0.###", Inv)}"
                        : $"{Calibration.ValueAt(j, h).ToString("0.#", Inv)} mm³/s";
                    ResultPick.Items.Add(new ComboBoxItem { Content = $"{where}  ({value})", Tag = h });
                }
                if (j.Kind == CalibrationKind.MaxFlow)
                    ResultPick.Items.Add(new ComboBoxItem { Content = "It never went bad (the full height)", Tag = j.TopZ });
                ResultPick.Visibility = Visibility.Visible;
                break;
            case CalibrationKind.Ironing:
                ResultLabel.Text = "Best ironed patch";
                for (var i = 1; i <= j.IroningFlows.Count; i++)
                    ResultPick.Items.Add(new ComboBoxItem { Content = $"{i}  ({j.IroningFlows[i - 1]:0}% ironing flow)", Tag = i });
                ResultPick.Visibility = Visibility.Visible;
                break;
            case CalibrationKind.Retraction:
                ResultLabel.Text = "Shortest with no strings";
                for (var i = 0; i < j.Retracts.Count; i++)
                    ResultPick.Items.Add(new ComboBoxItem { Content = $"{j.Retracts[i].Length:0.0} mm{(i == 0 ? "  (bottom)" : i == j.Retracts.Count - 1 ? "  (top)" : "")}", Tag = i });
                ResultPick.Visibility = Visibility.Visible;
                break;
            case CalibrationKind.ZOffset:
                ResultLabel.Text = j.Sheet ? "How the sheet looks" : "Best square";
                for (var i = 0; i < j.ZSteps.Count; i++)
                    ResultPick.Items.Add(new ComboBoxItem
                    {
                        Content = j.Sheet && i < ZLadder.Looks.Length
                            ? $"{ZLadder.Looks[i].Look}  ({(j.ZSteps[i] == 0 ? "keep it" : Signed(j.ZSteps[i]) + " mm")})"
                            : $"{i + 1}  ({Signed(j.ZSteps[i])} mm{(j.ZSteps[i] == 0 ? ", as it is now" : "")})",
                        Tag = i,
                    });
                ResultPick.Visibility = Visibility.Visible;
                TakeMesh(j);
                break;
            case CalibrationKind.Temperature:
                ResultLabel.Text = "Best block";
                for (var i = 0; i < j.Bands.Count; i++)
                    ResultPick.Items.Add(new ComboBoxItem { Content = $"{j.Bands[i].Temp} °C{(i == 0 ? "  (bottom)" : i == j.Bands.Count - 1 ? "  (top)" : "")}", Tag = i });
                ResultPick.Visibility = Visibility.Visible;
                break;
            default:
                ResultLabel.Text = j.Kind == CalibrationKind.PressureAdvance ? "Height of the sharpest corners" : "Height where it first goes bad";
                ResultHeight.Visibility = ResultUnit.Visibility = Visibility.Visible;
                break;
        }
        if (j.Kind == CalibrationKind.PressureAdvance && (j.SpoolPa != null || j.PresetPa != null))
            ResultDetail.Text += "\nBefore this test: " + string.Join("; ", new[]
            {
                j.SpoolPa is { } s ? $"the ACE had {s.ToString("0.###", Inv)} on this spool{MarkNear(j, s)}" : null,
                j.PresetPa is { } pp ? $"the preset had {pp.ToString("0.###", Inv)}{MarkNear(j, pp)}" : null,
            }.OfType<string>()) + ".";
        ClaudeBox.Visibility = Visibility.Visible;
        ClaudeHint.Text = "Claude gets a picture from the printer's camera and what every part of the print is. Phone photos show far more: " +
                          j.Kind switch
                          {
                              CalibrationKind.Temperature or CalibrationKind.Cooling => "one of the front and one from the left side (the points), in good light.",
                              CalibrationKind.PressureAdvance => "one looking straight at a corner, with light from the side, and one of the front (the numbers).",
                              CalibrationKind.MaxFlow => "the front and one side, with light from the side so roughness shows.",
                              CalibrationKind.Retraction => "the gap between the towers against a dark background.",
                              CalibrationKind.ZOffset => "the whole sheet from above, then close-ups of each corner and the middle, with light from the side. It also gets the bed mesh the printer measured.",
                              _ => "close-ups of the tops at a low angle, with one light from the side.",
                          } + " Add them if you can.";
        ShowPhotos();
        var mine = SlicerProfiles.UserNames("filament").Contains(j.Filament);
        SaveTarget.Text = j.Kind == CalibrationKind.ZOffset
            ? $"Saves the Z offset in your printer profile \"{SlicerProfiles.Pretty(j.Machine ?? "")}\" (now {j.BaseZ:0.###} mm): every print sliced from then on starts at that height. " +
              "If one area looked different from the rest, fix that first (see Ask Claude): Z offset can't."
            : mine
            ? $"Saves into your preset \"{SlicerProfiles.Pretty(j.Filament)}\", with a note of where the value came from. Your other PCs get it too."
            : $"\"{SlicerProfiles.Pretty(j.Filament)}\" is one of {SlicerProfiles.SlicerName}'s own presets, so this makes a new preset of yours built on it, with the value in it.";
        Result_Changed(this, null!);
    }

    (string Key, string Value, string Shown, string? ExtraKey, string? ExtraValue)? Result()
    {
        var j = _job!;
        switch (j.Kind)
        {
            case CalibrationKind.Cooling when ResultPick.SelectedItem is ComboBoxItem { Tag: int band }:
            {
                var v = j.Fans[band].Percent.ToString(Inv);
                return ("overhang_fan_speed", v, $"Fan {v}% for overhangs and bridges, and at most {v}% elsewhere", "fan_max_speed", v);
            }
            case CalibrationKind.Flow or CalibrationKind.FlowFine when ResultPick.SelectedItem is ComboBoxItem { Tag: int patch }:
            {
                var v = Calibration.FlowFor(j, patch).ToString("0.###", Inv);
                return ("filament_flow_ratio", v, $"Flow ratio {v} (was {j.BaseFlow.ToString("0.###", Inv)})", null, null);
            }
            case CalibrationKind.Ironing when ResultPick.SelectedItem is ComboBoxItem { Tag: int patch }:
            {
                var v = j.IroningFlows[patch - 1].ToString("0.#", Inv) + "%";
                return ("filament_ironing_flow", v, $"Ironing flow {v} for this filament", null, null);
            }
            case CalibrationKind.Retraction when ResultPick.SelectedItem is ComboBoxItem { Tag: int step }:
            {
                var v = j.Retracts[step].Length.ToString("0.0#", Inv);
                return ("filament_retraction_length", v, $"Retraction {v} mm", null, null);
            }
            case CalibrationKind.ZOffset when ResultPick.SelectedItem is ComboBoxItem { Tag: int sq }:
            {
                var change = j.ZSteps[sq];
                var v = Math.Round(j.BaseZ + change, 3).ToString("0.###", Inv);
                return ("z_offset", v, change == 0 ? (j.Sheet ? $"Z offset stays {v} mm" : $"Z offset stays {v} mm (square {sq + 1} is the height it prints at now)")
                                                   : $"Z offset {v} mm ({Signed(change)} mm from {j.BaseZ:0.###})", null, null);
            }
            case CalibrationKind.Temperature when ResultPick.SelectedItem is ComboBoxItem { Tag: int band }:
            {
                var t = j.Bands[band].Temp;
                var first = t + j.FirstLayerExtra;
                return ("nozzle_temperature", t.ToString(Inv), $"Nozzle {t} °C (first layer {first} °C)", "nozzle_temperature_initial_layer", first.ToString(Inv));
            }
            case CalibrationKind.PressureAdvance or CalibrationKind.MaxFlow when PickedHeight() is { } mm:
            {
                if (j.Kind == CalibrationKind.PressureAdvance)
                {
                    var pa = Calibration.ValueAt(j, mm).ToString("0.####", Inv);
                    return ("pressure_advance", pa, $"Pressure advance {pa}", null, null);
                }
                var failed = Calibration.ValueAt(j, mm);
                var safe = Calibration.SafeMaxFlow(failed).ToString("0.#", Inv);
                return ("filament_max_volumetric_speed", safe, $"Max flow {safe} mm³/s (it went bad at {failed.ToString("0.#", Inv)}; 10% under that)", null, null);
            }
        }
        return null;
    }

    /// <summary>Pressure advance and max flow: the height picked from the numbers on the print, or typed (older prints had none).</summary>
    double? PickedHeight() =>
        _job!.Marks.Count > 0
            ? ResultPick.SelectedItem is ComboBoxItem { Tag: double h } ? h : null
            : double.TryParse(ResultHeight.Text.Replace(',', '.'), NumberStyles.Float, Inv, out var mm) && mm > 0 && mm <= _job.TopZ + 1 ? mm : null;

    void Result_Changed(object sender, EventArgs e)
    {
        if (_job == null || ResultPanel.Visibility != Visibility.Visible) return;
        var r = Result();
        ResultValue.Text = r?.Shown ?? (_job.Kind is CalibrationKind.PressureAdvance or CalibrationKind.MaxFlow && ResultHeight.Text.Length > 0
            ? $"Give the height in mm, from the plate (0 to {_job.TopZ:0})." : "");
        SaveButton.IsEnabled = r != null && _job.Saved == null;
    }

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Result() is not { } r || _job == null) return;
        if (_job.Kind == CalibrationKind.ZOffset)
        {
            // The printer profile, not the filament preset.
            try
            {
                var sq = (int)((ComboBoxItem)ResultPick.SelectedItem).Tag;
                var value = ZLadder.Save(_job, _job.ZSteps[sq]);
                SaveButton.IsEnabled = false;
                Note(ResultNote, $"Saved: Z offset {value:0.###} mm in \"{SlicerProfiles.Pretty(_job.Machine ?? "")}\". Re-slice a plate (or print from the Library, " +
                                 "which re-slices when needed) to use it. The Slicer tab picks it up by itself.", Colors2.Green);
            }
            catch (Exception ex)
            {
                Log.Warn("Calibration: couldn't save the Z offset", ex);
                Note(ResultNote, $"It wasn't saved: {PlainError.Text(ex)}", Colors2.Red);
            }
            return;
        }
        try
        {
            var how = _job.Kind switch
            {
                CalibrationKind.Flow => $"flow test, patch {(ResultPick.SelectedItem as ComboBoxItem)?.Tag}",
                CalibrationKind.FlowFine => $"fine flow test, patch {(ResultPick.SelectedItem as ComboBoxItem)?.Tag}",
                CalibrationKind.Temperature => "temperature tower",
                CalibrationKind.Cooling => "cooling tower",
                CalibrationKind.Retraction => "retraction towers",
                CalibrationKind.Ironing => $"ironing test, patch {(ResultPick.SelectedItem as ComboBoxItem)?.Tag}",
                CalibrationKind.PressureAdvance => $"pressure advance tower, {PickedHeight():0.#} mm",
                _ => $"max flow vase, went bad at {PickedHeight():0.#} mm",
            };
            var name = Calibration.SaveResult(_job, r.Key, r.Value, $"{how} on {_job.Printer} T{_job.Head}, {DateTime.Now:yyyy-MM-dd}", r.ExtraKey, r.ExtraValue);
            SaveButton.IsEnabled = false;
            Note(ResultNote, $"Saved in \"{SlicerProfiles.Pretty(name)}\": {r.Shown}. The Slicer tab picks it up by itself.", Colors2.Green);

            // Pressure advance also goes on the spool, so MultiACE applies the same value whenever it loads it.
            if (_job.Kind == CalibrationKind.PressureAdvance && _job.SpoolId is { } spool && _job.NozzleKey is { } nozzle
                && double.TryParse(r.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var pa))
            {
                var spoolNote = JobPrinter is { IsOnline: true } jp
                    ? await TrySpoolAsync(jp, spool, nozzle, pa)
                    : $" {_job.Printer} is offline, so it isn't on the spool yet; Save again once it's back.";
                if (spoolNote.Contains("isn't")) SaveButton.IsEnabled = true;
                Note(ResultNote, $"Saved in \"{SlicerProfiles.Pretty(name)}\": {r.Shown}.{spoolNote} The Slicer tab picks it up by itself.", Colors2.Green);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Calibration: couldn't save the result", ex);
            Note(ResultNote, $"It wasn't saved: {PlainError.Text(ex)}", Colors2.Red);
        }
    }

    static async Task<string> TrySpoolAsync(PrinterViewModel p, string spool, string nozzle, double pa)
    {
        try
        {
            await p.SetSpoolPressureAdvanceAsync(spool, nozzle, pa);
            Log.Info($"Calibration: pressure advance {pa} stored on {p.Name} spool {spool} ({nozzle})");
            return " Also stored on the spool, so the printer uses it whenever that spool loads.";
        }
        catch (Exception ex)
        {
            Log.Warn("Calibration: couldn't store pressure advance on the spool", ex);
            return $" It isn't on the spool yet ({PlainError.Text(ex)}); Save again to retry.";
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------

    /// <summary>What one of ForgeControl's own test prints is and how to read it (the wizard shows it too).</summary>
    public static string What(CalibrationJob j) => j.Kind switch
    {
        CalibrationKind.Flow or CalibrationKind.FlowFine =>
            $"Nine patches, numbered on the tab in front: 1 has the least filament ({Pct(j.Factors.FirstOrDefault())}), 9 the most " +
            $"({Pct(j.Factors.LastOrDefault())}), 5 is the preset as it is. Look at the tops in good light from a low angle, and run a " +
            "fingernail across them. Check each patch:\n" +
            "1. Too little: thin lines with gaps or grooves between them, or a top you can see the infill through.\n" +
            "2. Too much: ridges, a rough or bumpy feel, lines piling up at the edges, or a blob at the corners.\n" +
            "3. Just right: lines that just touch, a flat, even top that feels smooth.\n" +
            "Pick the smoothest. Between two, take the lower number: slightly under looks better than over." +
            (j.Kind == CalibrationKind.Flow ? " Then run Flow ratio, fine to get it exact." : ""),
        CalibrationKind.Cooling => $"Blocks with the part fan from {j.Fans.FirstOrDefault()?.Percent}% at the bottom to {j.Fans.LastOrDefault()?.Percent}% at the top, " +
                                   "each with its fan % on the front, all at your preset's temperature. Check each block:\n" +
                                   "1. Point on the left (overhang): too little fan droops, curls up or is rough and stringy underneath.\n" +
                                   "2. Bridge on the right: too little fan sags; enough fan gives straight, tight lines.\n" +
                                   "3. Layers: too much fan gives weak layers that split when you bend the tower, or a block that warps or cracks " +
                                   "(watch for this with PETG, ABS and ASA).\n" +
                                   "Pick the block with the cleanest point and bridge whose layers still hold firmly. Between two, take the lower fan.",
        CalibrationKind.PressureAdvance => (j.Copies > 1 ? $"{j.Copies} thin-walled square towers, all the same (several so each has time to cool). " : "A thin-walled square tower. ") +
                                           $"Pressure advance starts at {j.Start:0.###} at the plate and rises {j.PerMm:0.###} every mm, to " +
                                           $"{j.Start + j.PerMm * j.TopZ:0.###} at the top" +
                                           (j.Marks.Count > 0 ? ", with heights (mm) numbered up the front. " : ". ") +
                                           "Look along each corner with light from the side:\n" +
                                           "1. Too low (lower down): the corner bulges out, and the wall is thicker just before it.\n" +
                                           "2. Too high (higher up): a gap, dip or thin spot just after the corner.\n" +
                                           "3. Just right: a crisp corner, and the wall even right up to it and after it.\n" +
                                           (j.Marks.Count > 0 ? "Read off the number next to where the corners look best (or between two numbers)"
                                                              : "Measure the height (mm from the plate) where the corners are sharpest") +
                                           (j.Copies > 1 ? ", on the best-looking tower." : ".") +
                                           " If it's a range, pick the middle of it.",
        CalibrationKind.Temperature => $"Blocks from {j.Bands.FirstOrDefault()?.Temp} °C at the bottom to {j.Bands.LastOrDefault()?.Temp} °C at the top, " +
                                       "5 °C apart, each with its temperature on the front. Go block by block and check four things:\n" +
                                       "1. Point on the left (overhang): too hot droops, curls or goes rough underneath.\n" +
                                       "2. Bridge on the right: too hot sags or has loose, droopy lines; too cold has gaps or broken lines.\n" +
                                       "3. Spike under the bridge: too hot leaves strings or hairs between it, the column and the pillar.\n" +
                                       "4. Front face and numbers: too cold looks dull, with gaps between the layers or a block that snaps off easily.\n" +
                                       "Pick the coolest block that passes all four. Cooler strings and droops less; hotter bonds the layers better, " +
                                       "so if a cooler block's layers come apart when you bend the tower, go one up.",
        CalibrationKind.Retraction => $"Two towers the nozzle jumps between every layer. The retraction starts at {j.Retracts.FirstOrDefault()?.Length:0.0} mm " +
                                      $"at the bottom and gets longer every 4 mm, to {j.Retracts.LastOrDefault()?.Length:0.0} mm at the top; each step's length " +
                                      "is on the front of the left tower. Hold it against something dark and check each step:\n" +
                                      "1. Too short: strings or hairs across the gap.\n" +
                                      "2. Long enough: a clean gap (a few wisps that brush off are fine).\n" +
                                      "3. Too long: blobs or small gaps on the towers' walls where the nozzle starts again.\n" +
                                      "Pick the shortest clean step. Going much longer than needed can cause clogs. If every step strings, the " +
                                      "temperature is likely too hot: check the temperature tower first.",
        CalibrationKind.ZOffset when j.Sheet =>
                                   "One 150 × 150 mm sheet, a single layer at your printer's height now. Leave it on the plate and look at all of it, " +
                                   "with light from the side:\n" +
                                   "1. Each corner, the front and back edges, and the middle: do they all look the same? If one area is different " +
                                   "(gaps in one corner, rough along the front), that's the bed or its mesh, not the Z offset: Ask Claude before saving.\n" +
                                   "2. Too high: lines apart and round, the plate showing between them (on a textured plate, black specks or stripes " +
                                   "through the color); it peels off as loose strands.\n" +
                                   "3. Too low: rough, ridged or see-through thin, plastic pushed up beside the lines.\n" +
                                   "4. Just right: the lines have merged into one even, flat sheet with no gaps and no ridges, and it comes off in one piece.\n" +
                                   "Pick how most of the sheet looks. After saving, print it again: it should come out just right.",
        CalibrationKind.ZOffset => $"One layer. The four corner squares and square {ZeroSquare(j)} in the middle print at your printer's height now; " +
                                   $"squares 1 to {j.ZSteps.Count} across the middle go from {Signed(j.ZSteps.FirstOrDefault())} mm (closest to the bed) " +
                                   $"to {Signed(j.ZSteps.LastOrDefault())} mm (furthest), each with its number on a tab in front. Check:\n" +
                                   $"1. Corners against square {ZeroSquare(j)}: if they all look alike, the bed is fine. If one looks different, that's the " +
                                   "bed or the mesh, not the Z offset: Ask Claude before saving.\n" +
                                   "2. Too high: separate lines with the plate showing between them (on a textured plate, black specks or stripes " +
                                   "through the yellow); the layer peels off as loose strands.\n" +
                                   "3. Too low: a rough, bumpy or see-through-thin layer, ridges, or lines squashed so flat the edges ripple.\n" +
                                   "4. Just right: the lines have merged into one even sheet that covers the plate, flat and smooth (on a textured " +
                                   "plate, a slightly matte, textured top with no plate showing), and it comes off in one piece.\n" +
                                   "Pick that square. If the best is square 1 or the last one, save it and run the test again: it centers on the new height.",
        CalibrationKind.Fit => "Let the parts cool first, and use calipers set to mm.\n" +
                               "1. Stand the block as it printed, the small hole at the front left. Measure left to right and front to back near the top.\n" +
                               "2. Measure both holes from above with the inside jaws. Turn them a little and take the widest reading.\n" +
                               "3. Put the outside jaws at the very bottom edge and measure left to right again: that catches the lip the first layer leaves.\n" +
                               "4. Keep the bridges in order (the number is on top), then turn them over one at a time. Look for straight, " +
                               "even lines that touch, with no sagging, loops or gaps. If two look the same, pick the higher number: it prints faster.",
        CalibrationKind.WallSpeed => $"A hollow tower. The outer wall goes from {j.Speeds.FirstOrDefault()?.Speed} mm/s at the bottom to " +
                                     $"{j.Speeds.LastOrDefault()?.Speed} mm/s at the top, 10 mm/s faster each block, with the speed on the front.\n" +
                                     "1. Hold it under one lamp and turn it slowly, so the light slides along each side. Look at all of them, the slanted one too.\n" +
                                     "2. Look for fine upright lines, evenly spaced along the whole wall. Tick every block that has them on any side.\n" +
                                     "3. Ripples only next to a corner are something else (vibration), and so is a change in shine from block to block. Leave those out.\n" +
                                     "If you can only just see them, compare with the smoothest block and tick the ones that are clearly worse.",
        CalibrationKind.Ironing => "Nine patches, numbered on the tab in front, with ironed tops: 1 has the least ironing flow (4%), 9 the most (26%). " +
                                   "Look at the tops at a low angle under one light. Check each patch:\n" +
                                   "1. Too little: the printed lines still show through the shine.\n" +
                                   "2. Too much: ridges, rough or over-full spots, or a blob at the edge.\n" +
                                   "3. Just right: an even, glassy shine with no lines and no ridges.\n" +
                                   "Pick the smoothest, most even shine.",
        _ => $"A single-wall vase. It starts at {j.Start:0.#} mm³/s just above the bottom and gets faster by {j.PerMm:0.##} mm³/s every mm, to " +
             $"{j.Start + j.PerMm * (j.TopZ - j.FromZ):0.#} at the top" +
             (j.Marks.Count > 0 ? ", with heights (mm) numbered at the left of the front. " : ". ") +
             "Look at the long walls with light from the side, from the bottom up, for the first place where:\n" +
             "1. The wall turns dull, rough or matte where it was glossy.\n" +
             "2. The wall gets thin, see-through, or has gaps or missing lines.\n" +
             "3. You hear clicking from the extruder while it printed (it skips).\n" +
             (j.Marks.Count > 0 ? "Pick the number where it first starts. If it's fine all the way up, pick \"never went bad\"."
                                : "Measure that height in mm from the plate. If it's fine all the way up, enter the full height.") +
             " The saved value is 10% under that, so prints never run at the edge.",
    };

    /// <summary>Where on the pressure advance tower a value falls: " (about the 15 mark)", or "" when it's off the tower.</summary>
    static string MarkNear(CalibrationJob j, double pa)
    {
        if (j.PerMm <= 0) return "";
        var h = (pa - j.Start) / j.PerMm;
        return h < 1 || h > j.TopZ ? ", off this tower" : $", about {h:0} mm up";
    }

    /// <summary>The first-layer square printed at the current height (1-based).</summary>
    static int ZeroSquare(CalibrationJob j) => Math.Max(0, j.ZSteps.FindIndex(s => Math.Abs(s) < 1e-9)) + 1;

    static string Pct(double factor) => ((factor - 1) * 100).ToString("+0.#;−0.#;0", Inv) + "%";

    static string Signed(double v) => v == 0 ? "0" : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("0.00", Inv);

    // ---- first-layer test: the mesh, photos, and Claude ----------------------------------------

    /// <summary>Keeps the bed mesh the printer measured while this test printed (it drops it after the print).</summary>
    void TakeMesh(CalibrationJob j)
    {
        if (j.Mesh != null || j.Printed is not { } printed || JobPrinter?.LastMesh is not { } m || m.At < printed.AddMinutes(-2)) return;
        j.Mesh = m.Rows;
        j.MeshMin = m.Min;
        j.MeshMax = m.Max;
        Calibration.Save(j);
    }

    static string PhotoFolder => System.IO.Path.Combine(ClaudeWorkspace.Folder, "photos");
    IEnumerable<string> Photos() => _job == null || !System.IO.Directory.Exists(PhotoFolder) ? Enumerable.Empty<string>()
        : System.IO.Directory.EnumerateFiles(PhotoFolder, _job.Id + "-photo-*").Order();

    void ShowPhotos()
    {
        var n = Photos().Count();
        PhotoText.Text = n == 0 ? "" : $"{n} photo{(n == 1 ? "" : "s")} added.";
    }

    void AddPhoto_Click(object sender, RoutedEventArgs e)
    {
        if (_job == null) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "A photo of the test print", Filter = "Photos|*.jpg;*.jpeg;*.png;*.heic;*.webp|All files|*.*", Multiselect = true };
        if (dlg.ShowDialog(this) != true) return;
        System.IO.Directory.CreateDirectory(PhotoFolder);
        var n = Photos().Count();
        foreach (var f in dlg.FileNames)
            System.IO.File.Copy(f, System.IO.Path.Combine(PhotoFolder, $"{_job.Id}-photo-{++n}{System.IO.Path.GetExtension(f).ToLowerInvariant()}"), true);
        ShowPhotos();
    }

    async void AskClaude_Click(object sender, RoutedEventArgs e)
    {
        if (_job is not { } j) return;
        AskClaudeButton.IsEnabled = false;
        try
        {
            TakeMesh(j);
            // A fresh picture from the printer's camera, next to the photos (Claude's own folder: it can open them).
            System.IO.Directory.CreateDirectory(PhotoFolder);
            // From every camera the printer has: its own, and a USB one when plugged in.
            var cameras = new List<string>();
            if (JobPrinter is { IsOnline: true } p)
                foreach (var (cam, bytes) in await p.CameraPicturesAsync())
                {
                    var f = System.IO.Path.Combine(PhotoFolder, $"{j.Id}-camera-{cam}-{DateTime.Now:HHmmss}.jpg");
                    await System.IO.File.WriteAllBytesAsync(f, bytes);
                    cameras.Add(f);
                }
            var pictures = Photos().Concat(cameras).ToList();
            var picText = pictures.Count > 0
                ? "Pictures (open each with Read): " + string.Join(", ", pictures) +
                  (cameras.Count > 0 ? ". The \"camera-built-in\" one is from the printer's chamber camera, looking from the front" +
                                       (cameras.Count > 1 ? "; the \"camera-usb\" one from its USB camera, another view of the same part" : "") +
                                       "; any others are my photos." : ".")
                : "There are no pictures: ask me to describe the print (or add a photo).";

            if (j.Kind != CalibrationKind.ZOffset)
            {
                // Every other test: what it is and what to look for (the same guide the window shows), and the choices.
                var shape = j.Kind switch
                {
                    CalibrationKind.Temperature or CalibrationKind.Cooling =>
                        "Shape: a tower of 8 mm blocks on a thin base, the bottom block first. Each block has a column on the left with its value raised " +
                        "on the front; a 45° point sticking out to the left of the column (overhang); a bridge from the column across to a thin pillar on " +
                        "the right; and a small cone (spike) on the floor under the bridge, so the nozzle jumps column → spike → pillar every layer " +
                        "(stringing).\n",
                    CalibrationKind.Flow or CalibrationKind.FlowFine or CalibrationKind.Ironing =>
                        "Shape: nine 24 mm square patches, 2 mm tall, each with its number on a lower tab in front.\n",
                    _ => "",
                };
                var choices = ResultPick.Items.OfType<ComboBoxItem>().Select(i => i.Content?.ToString()).OfType<string>().ToList();
                var spoolPa = j.SpoolPa is { } spa ? $" The ACE had pressure advance {spa.ToString("0.###", Inv)} stored on this spool, and this test printed with it." : "";
                if (j.Kind == CalibrationKind.PressureAdvance) spoolPa = ResultDetail.Text.Contains("Before this test") ? " " + ResultDetail.Text[(ResultDetail.Text.IndexOf("Before this test", StringComparison.Ordinal))..] : "";
                var ask =
                    $"Please help me read my {j.Title.ToLowerInvariant()} calibration test print from ForgeControl. Printer {j.Printer}, toolhead T{j.Head}, " +
                    $"filament {SlicerProfiles.Pretty(j.Filament)}.{spoolPa}\n\n" + shape +
                    "What it is and what to look for:\n" + What(j) + "\n\n" +
                    (choices.Count > 0 ? "The choices I can pick from in ForgeControl: " + string.Join("; ", choices) + ".\n\n" : "") +
                    picText + "\n\n" +
                    "Please go through the print part by part against those checks, saying what you see in each and which way it's off (too much or " +
                    "too little). Then tell me which choice to pick, and why. Our goal is the best print quality this filament can give. If the best " +
                    "is at an end of the range, or you can't tell parts apart from the pictures, say so and suggest what photo or retest would settle " +
                    "it. Don't change any settings or start prints: I'll pick it in ForgeControl.";
                var askShown = $"Check my {j.Title.ToLowerInvariant()} test ({j.Printer} T{j.Head}, {pictures.Count} picture{(pictures.Count == 1 ? "" : "s")})";
                if (Application.Current.MainWindow is MainWindow mw && mw.AskClaude(askShown, ask))
                    Note(ResultNote, "Asked Claude: its answer is in the Claude panel. Then pick it here.", (Brush)FindResource("TextFillColorSecondaryBrush"));
                else Note(ResultNote, "The Claude panel couldn't take the question (is Claude set up, and not busy?).", Colors2.Amber);
                return;
            }

            var squares = string.Join("; ", j.ZSteps.Select((s, i) => $"square {i + 1}: {Signed(s)} mm"));
            var mesh = j.Mesh is { } rows
                ? $"The bed mesh the printer measured for this print ({rows.Count} rows front to back, {rows[0].Count} points each, mm; " +
                  $"area {Fmt(j.MeshMin)} to {Fmt(j.MeshMax)}): {string.Join(" | ", rows.Select(r => string.Join(" ", r.Select(v => v.ToString("0.000", Inv)))))}. " +
                  $"In short: {ZLadder.MeshSummary(rows)}."
                : "The bed mesh from this print wasn't captured (ForgeControl may not have been watching while it printed).";
            var looks = string.Join("; ", j.ZSteps.Select((s, i) => i < ZLadder.Looks.Length ? $"\"{ZLadder.Looks[i].Look}\" ({(s == 0 ? "keep it" : Signed(s) + " mm")})" : ""));
            var prompt = j.Sheet
                ? $"Please help me read my first-layer (Z offset) test print from ForgeControl. Printer {j.Printer}, toolhead T{j.Head}, " +
                  $"filament {SlicerProfiles.Pretty(j.Filament)}, printer profile \"{SlicerProfiles.Pretty(j.Machine ?? "")}\" with Z offset {j.BaseZ:0.###} mm now.\n\n" +
                  $"The print is one layer ({ZLadder.Height:0.0} mm): a single {ZLadder.Side:0} × {ZLadder.Side:0} mm sheet in the middle of the bed, all at the current height. " +
                  "The printer probed a mesh over that area just before printing.\n\n" +
                  mesh + "\n\n" + picText + "\n\n" +
                  "Please: 1) Go round the sheet: each corner, the front and back edges, the left and right edges, and the middle. Say how each looks. " +
                  "If one area differs from the rest (gaps in one corner, squashed or rough along one edge), say which, and use the mesh numbers to tell me " +
                  "whether it's the bed or plate (dirt under the plate, plate not seated flat), a mesh that's too coarse there, or something else, and what to " +
                  "check. Z offset can't fix one area, so say so. 2) Judge how most of the sheet looks: lines merged into one even, flat layer is right; lines apart " +
                  "with the plate showing between them (on a textured plate, its texture or black specks showing through) is too high; rough, ridged, see-through " +
                  "thin or plastic pushed up beside the lines is too low. Regular diagonal stripes across the whole sheet in a phone photo can be moiré from the " +
                  $"camera, not the print. The choices I can pick from: {looks}. Tell me which one to pick, and why. Don't change any settings or start prints: " +
                  "I'll pick it in ForgeControl."
                : $"Please help me read my first-layer (Z offset) test print from ForgeControl. Printer {j.Printer}, toolhead T{j.Head}, " +
                $"filament {SlicerProfiles.Pretty(j.Filament)}, printer profile \"{SlicerProfiles.Pretty(j.Machine ?? "")}\" with Z offset {j.BaseZ:0.###} mm now.\n\n" +
                $"The print is one layer: four corner squares (22 mm) near the bed corners and {j.ZSteps.Count} numbered squares (24 mm) in a row across the middle, " +
                $"each with its number on a tab in front (2 mm apart from the square). The corners and square {ZeroSquare(j)} print at the current height; " +
                $"{squares} (negative = closer to the bed).\n\n" +
                mesh + "\n\n" + picText + "\n\n" +
                $"Please: 1) Compare the four corners with the middle (square {ZeroSquare(j)}). If one area looks different (gaps or squashed lines), say which, and use the " +
                "mesh numbers to tell me whether it's the bed or plate (dirt under the plate, plate not seated flat), a mesh that's too coarse there, or something " +
                "else, and what to check. Z offset can't fix one corner, so say so. 2) If the corners look alike, tell me which middle square has the best first " +
                "layer (lines merged into one even sheet covering the plate, flat and smooth: no plate showing between lines, no ridges or rough/see-through areas) " +
                "and why. The plate may be textured: its texture showing through gaps means too high. Regular diagonal stripes across every square in a phone " +
                "photo can be moiré from the camera, not the print. If two are equally good or the best is at an end of the row, say so and suggest saving it " +
                "and running the test again. Don't change any settings or start prints: I'll pick the square in ForgeControl.";
            var shown = $"Check my first-layer test ({j.Printer} T{j.Head}, {pictures.Count} picture{(pictures.Count == 1 ? "" : "s")}{(j.Mesh != null ? ", bed mesh" : "")})";
            if (Application.Current.MainWindow is MainWindow main && main.AskClaude(shown, prompt))
                Note(ResultNote, $"Asked Claude: its answer is in the Claude panel. Then pick {(j.Sheet ? "how it looks" : "the square")} here.", (Brush)FindResource("TextFillColorSecondaryBrush"));
            else Note(ResultNote, "The Claude panel couldn't take the question (is Claude set up, and not busy?).", Colors2.Amber);
        }
        catch (Exception ex) { Note(ResultNote, "Couldn't ask Claude: " + PlainError.Text(ex), Colors2.Red); }
        finally { AskClaudeButton.IsEnabled = true; }
    }

    static string Fmt(double[]? xy) => xy is { Length: 2 } ? $"({xy[0]:0},{xy[1]:0})" : "?";

    static string Minutes(double m) => m >= 60 ? $"{(int)(m / 60)} h {(int)(m % 60)} min" : $"{Math.Max(1, m):0} min";

    static void Note(TextBlock t, string text, Brush brush) { t.Text = text; t.Foreground = brush; }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
