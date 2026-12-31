using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// The calibration wizard: the right pane of the main window, beside the Slicer tab, that takes a filament (or the
/// printer) through calibration, one step at a time, each in four phases: set up, print, read, save. Temperature, flow
/// and pressure advance use the slicer's own tests (set up and sliced in the Slicer tab; its Print comes back here and
/// goes to the toolhead being tested); retraction, cooling, max speed and the first layer are ForgeControl's own, made
/// right here. It checks the printer, then prints: a test prints as soon as its checks pass, so the click that made it
/// is the consent. It follows the print, shows it when it's done with a picture from before the bed lowered, and saves
/// the pick into the preset.
/// </summary>
public partial class CalibrationWizardPane : UserControl
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    enum Phase { SetUp, Waiting, Making, Ready, Printing, Read }

    readonly IList<PrinterViewModel> _printers = ((App)Application.Current).Printers;
    WizardStep _step = CalibrationWizard.Steps[0];
    CalibrationJob? _job;
    SlicerTest? _test;
    bool _waiting;          // asked the slicer for a test; its Print comes here
    bool _making;           // making one of ForgeControl's own tests
    bool _showStep;         // everything's done, but a step was picked to redo (or the optional one)
    enum PrinterStep { FirstLayer, Align, WallSpeed }
    PrinterStep _printerStep;   // printer mode: the step that's showing
    bool _align => _printerStep == PrinterStep.Align;
    bool _measuring;        // the printer is measuring pressure advance itself (Measure on the printer)
    bool _wasPrinting;      // the test was seen printing (to notice it finishing)
    double? _picked;        // the choice picked in the read phase
    CancellationTokenSource? _cts;
    PrinterViewModel? _watched;
    PrinterViewModel? _listed;   // the printer whose toolheads are in the list: its filament can change while it shows
    string? _autoPreset;         // the preset picked for the spool (another one was picked by hand)
    bool _relabeling;
    DateTime _lastLive;

        /// <summary>Opens the wizard in the main window's right pane, for this printer and toolhead when given.</summary>
    public static void Open(PrinterViewModel? printer = null, int? head = null, bool printerMode = false) =>
        (Application.Current.MainWindow as MainWindow)?.OpenWizard(printer, head, printerMode);

    /// <summary>Opens the wizard on a test made earlier (Tools → Test prints), to print it or say what you see.</summary>
    public static void Open(CalibrationJob job) =>
        (Application.Current.MainWindow as MainWindow)?.OpenWizard(job);

    /// <summary>The pane is shown for this printer and toolhead (when given): the main window calls this.</summary>
    public void Prepare(PrinterViewModel? printer = null, int? head = null, bool printerMode = false)
    {
        Choose(printer, head, printerMode);
        if (printerMode) return;
        PickUpWaiting(printer?.Name, head);
        _ = LookForWaitingAsync(printer?.Name, head);
    }

    readonly HashSet<string> _pickedUp = new();   // tests the pane went to by itself: once each, then it opens as usual

    /// <summary>Goes to the test that printed and still waits for what you see on it (or is printing now).</summary>
    bool PickUpWaiting(string? printer, int? head)
    {
        if (_job is { Printed: not null } shown && _pickedUp.Contains(shown.Id) || _waiting || _making || _measuring) return false;
        if (WaitingTests.Waiting(Calibration.Jobs().Where(j => !_pickedUp.Contains(j.Id) && _printers.Any(p => p.Name == j.Printer)), printer, head) is not { } job) return false;
        _pickedUp.Add(job.Id);
        Prepare(job);
        return true;
    }

    /// <summary>The same for a test this PC doesn't know about yet: printed while the app was closed, or started on another PC.</summary>
    async Task LookForWaitingAsync(string? printer, int? head)
    {
        (object?, int, string?, WizardStep, CalibrationJob?, bool) Showing() => (Printer, Head, Preset, _step, _job, _showStep);
        var before = Showing();
        await WaitingTests.LookAsync(_printers.ToList());
        // Only while the pane is as it was opened: not under your hands.
        if (IsVisible && Showing() == before) PickUpWaiting(printer, head);
    }

    void Choose(PrinterViewModel? printer, int? head, bool printerMode)
    {
        if (printer != null) PrinterBox.SelectedItem = PrinterBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag == printer);
        UpdateHeads();
        if (head is int h) HeadBox.SelectedItem = HeadBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is int x && x == h);
        if (printerMode) PrinterMode.IsChecked = true;
        else if (head != null) FilamentMode.IsChecked = true;
        Refresh();
    }

    /// <summary>The pane is shown on one of the tests made earlier, to print it or say what you see.</summary>
    public void Prepare(CalibrationJob job)
    {
        var p = ((App)Application.Current).Printers.FirstOrDefault(x => x.Name == job.Printer);
        Choose(p, job.Head, ForPrinter(job.Kind));
        if (ForPrinter(job.Kind)) _printerStep = job.Kind == CalibrationKind.WallSpeed ? PrinterStep.WallSpeed : PrinterStep.FirstLayer;
        else
        {
            if (PresetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == job.Filament) is { } item) PresetBox.SelectedItem = item;
            _step = CalibrationWizard.Steps.FirstOrDefault(s => CalibrationWizard.KindOf(s) == job.Kind, _step);
        }
        CancelWaiting();
        _job = job;
        _showStep = true;
        Refresh();
    }

    /// <summary>The canvas was hidden (the pane was closed): stop following a print and stop taking the slicer's handover.</summary>
    public void Leave()
    {
        _cts?.Cancel();
        Watch(null);
        CancelWaiting();
    }

    public CalibrationWizardPane()
    {
        InitializeComponent();
        foreach (var p in _printers) PrinterBox.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        PrinterBox.SelectedIndex = _printers.Count > 0 ? 0 : -1;
        if (_printers.Count == 0) Say(SetupNote, "Add a printer first (⚙ Settings → Printers).", Colors2.Amber);
        // The pane lives as long as the main window, so these stay subscribed.
        Calibration.Changed += OnJobsChanged;
        SlicerView.CalibrationAnswer += OnSlicerAnswer;
        SlicerView.CalibrationPrintFailed += OnPrintFailed;
        Refresh();
    }

    /// <summary>The main window that owns this pane (null when it is built on its own, as tests do).</summary>
    MainWindow? Host => Window.GetWindow(this) as MainWindow;

    void Close_Click(object sender, RoutedEventArgs e) => Host?.CloseWizard();

    PrinterViewModel? Printer => (PrinterBox.SelectedItem as ComboBoxItem)?.Tag as PrinterViewModel;
    int Head => FilamentSide && HeadBox.SelectedItem is ComboBoxItem { Tag: int h } ? h : 0;
    string? Preset => (PresetBox.SelectedItem as ComboBoxItem)?.Tag as string;
    bool FilamentSide => FilamentMode.IsChecked == true;

    /// <summary>The tests that belong to the printer, not to a filament.</summary>
    static bool ForPrinter(CalibrationKind k) => k is CalibrationKind.ZOffset or CalibrationKind.WallSpeed;

    /// <summary>The test the current step runs.</summary>
    CalibrationKind Kind => FilamentSide ? CalibrationWizard.KindOf(_step)
        : _printerStep == PrinterStep.WallSpeed ? CalibrationKind.WallSpeed : CalibrationKind.ZOffset;
    bool InSlicer => FilamentSide && CalibrationWizard.InSlicer(_step);

    // ---- choosing what to calibrate -------------------------------------------------------------

    void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        CancelWaiting();
        _job = null;
        _showStep = false;
        _printerStep = PrinterStep.FirstLayer;
        Refresh();
    }

    void Printer_Changed(object sender, SelectionChangedEventArgs e)
    {
        HeadBox.Items.Clear();
        if (_listed != null) _listed.Changed -= OnListedChanged;
        _listed = Printer;
        if (_listed != null) _listed.Changed += OnListedChanged;
        if (Printer is not { } p) { Refresh(); return; }
        var heads = p.Tools.Count > 0 ? p.Tools.Count : 4;
        for (var h = 0; h < heads; h++)
            HeadBox.Items.Add(new ComboBoxItem { Content = HeadText(p, h), Tag = h });
        HeadBox.SelectedIndex = 0;
        if (!FilamentSide) { _job = null; Refresh(); }
    }

    /// <summary>"T1 · Sunlu PLA". A printer that hasn't answered yet isn't called empty.</summary>
    static string HeadText(PrinterViewModel p, int head)
    {
        var loaded = FilamentCheck.LoadedFor(p, head);
        return loaded.Empty && !p.IsOnline ? $"T{head}" : $"T{head} · {loaded.Text}";
    }

    void OnListedChanged()
    {
        if (IsVisible) UpdateHeads();
    }

    /// <summary>
    /// The toolheads' filaments as they are now. The pane is built before the printers have answered, and a spool can be
    /// swapped while it shows. A preset picked for the old spool follows; one picked by hand, or a test under way, stays.
    /// </summary>
    internal void UpdateHeads()
    {
        if (Printer is not { } p || HeadBox.SelectedItem is not ComboBoxItem { Tag: int head } at) return;
        var changed = false;
        foreach (var i in HeadBox.Items.Cast<ComboBoxItem>())
        {
            var text = HeadText(p, (int)i.Tag);
            if (text == i.Content as string) continue;
            i.Content = text;
            changed |= i == at;
        }
        if (!changed) return;
        // A closed ComboBox keeps showing the text it had when the item was picked: pick it again.
        _relabeling = true;
        HeadBox.SelectedItem = null;
        HeadBox.SelectedItem = at;
        _relabeling = false;
        if (_job != null || _waiting || _making || _measuring || Preset != _autoPreset) return;
        if (FilamentPicks.PresetFor(FilamentCheck.LoadedFor(p, head)) is { } best && best != Preset) PickPreset(p);
        else Refresh();
    }

    void Head_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_relabeling && Printer is { } p && HeadBox.SelectedIndex >= 0) PickPreset(p);
    }

    void PickPreset(PrinterViewModel p)
    {
        var loaded = FilamentCheck.LoadedFor(p, Head);
        PresetBox.Items.Clear();
        foreach (var n in ProjectConverter.Filaments()) PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
        var best = FilamentPicks.PresetFor(loaded);
        PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == best)
                                 ?? (PresetBox.Items.Count > 0 ? PresetBox.Items[0] : null);
        _autoPreset = Preset;
    }

    void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        CancelWaiting();
        _job = null;
        _showStep = false;
        ForgetPreset();
        _step = NextStep();
        // A test of this spool that printed and has no result yet comes first.
        if (Printer is { } p && Preset is { } preset && WaitingTests.Waiting(Calibration.Jobs().Where(j => !ForPrinter(j.Kind)), p.Name, Head, preset) is { } job)
        {
            _step = CalibrationWizard.Steps.FirstOrDefault(s => CalibrationWizard.KindOf(s) == job.Kind, _step);
            _job = job;
        }
        Refresh();
    }

    /// <summary>What's in the way of testing this spool, or null.</summary>
    string? Problem()
    {
        if (Printer is not { } p) return "Pick a printer.";
        if (!p.Features.Calibration) return "This printer doesn't offer that.";
        if (!FilamentSide) return null;
        if (Preset is not { } preset) return "Pick the slicer preset for this spool.";
        var loaded = FilamentCheck.LoadedFor(p, Head);
        if (loaded.Empty) return $"T{Head} has no filament loaded. Load the spool you want to calibrate first.";
        var want = ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(preset));
        if (ProjectConverter.MaterialOf(loaded.Type) != want)
            return $"T{Head} has {loaded.Type} loaded, but {SlicerProfiles.Pretty(preset)} is {want}. Pick its preset or load that spool.";
        return null;
    }

    HashSet<WizardStep>? _done;
    Dictionary<CalibrationKind, DateTime>? _doneDates;

    /// <summary>
    /// The steps done for this preset: a test saved on this PC, or a note in the preset itself (so a preset calibrated on
    /// another PC, and a value kept as it is, count too). Worked out once per refresh, not once per use.
    /// </summary>
    HashSet<WizardStep> DoneSteps
    {
        get
        {
            if (_done != null) return _done;
            // The saved results are read once, here, and shared with the dates the step list shows.
            _doneDates ??= Preset is { } saved ? Calibration.DoneFor(saved) : new Dictionary<CalibrationKind, DateTime>();
            return _done = Preset is { } preset ? CalibrationStatus.Done(preset, Flat(), _doneDates) : new HashSet<WizardStep>();
        }
    }

    /// <summary>When each step's result was saved on this PC (the step list shows the date when the preset shows no value).</summary>
    Dictionary<CalibrationKind, DateTime> DoneDates =>
        _doneDates ??= Preset is { } preset ? Calibration.DoneFor(preset) : new();

    WizardStep NextStep()
    {
        var done = DoneSteps;
        return CalibrationWizard.Steps.FirstOrDefault(s => !done.Contains(s) && !CalibrationWizard.Optional(s),
                                                      CalibrationWizard.Steps[^1]);
    }

    bool AllDone()
    {
        var done = DoneSteps;
        return CalibrationWizard.Steps.Where(s => !CalibrationWizard.Optional(s)).All(done.Contains);
    }

    /// <summary>The printer's last saved first-layer test, or null.</summary>
    DateTime? ZDone() => PrinterDone(CalibrationKind.ZOffset);

    /// <summary>When this printer's own test was last saved, or null.</summary>
    DateTime? PrinterDone(CalibrationKind kind) =>
        Printer is { } p ? Calibration.Jobs().Where(j => j.Kind == kind && j.Saved != null && j.Printer == p.Name)
                                         .Select(j => j.Saved).Max() : null;

    /// <summary>When the printer's own toolhead alignment was last marked done here, or null.</summary>
    DateTime? AlignDone() => Printer is { } p && App.Settings.ToolheadsAligned.TryGetValue(p.Name, out var d) ? d : null;

    /// <summary>
    /// Set while this window writes to the preset. The write fires Calibration.Changed, which would refresh the window a
    /// second time; that event is let go once, so the window redraws once.
    /// </summary>
    bool _ownChange;

    /// <summary>A write to the preset from this window: its change event is not turned into a redraw.</summary>
    T OwnWrite<T>(Func<T> write)
    {
        _ownChange = true;
        try { return write(); }
        finally { _ownChange = false; }
    }

    void OnJobsChanged()
    {
        if (_ownChange) { _ownChange = false; return; }
        Dispatcher.BeginInvoke(() =>
        {
            ForgetPreset();
            // The result was entered, or the test set aside, in another window or on another PC.
            if (_job is { Printed: not null, Saved: null } at && Calibration.Shared().FirstOrDefault(j => j.Id == at.Id) is { } now && (now.Gone || now.Saved != null)) _job = null;
            if (_job == null && FilamentSide && DoneSteps.Contains(_step)) _step = NextStep();
            Refresh();
        });
    }

    // ---- drawing it ------------------------------------------------------------------------------

    JsonObject? _flat;
    bool _flatRead;

    /// <summary>The preset flattened: read once per refresh, as it is read many times while drawing.</summary>
    JsonObject? Flat()
    {
        if (_flatRead) return _flat;
        _flatRead = true;
        try { return _flat = Preset is { } p ? SlicerProfiles.Flatten("filament", p) : null; }
        catch { return _flat = null; }
    }

    /// <summary>Forgets the preset's values and its done steps: the next read takes them again. Call on any change to them.</summary>
    void ForgetPreset()
    {
        _flat = null;
        _flatRead = false;
        _done = null;
        _doneDates = null;
    }

    void Refresh()
    {
        if (!IsInitialized) return;
        ForgetPreset();
        var filament = FilamentSide;
        HeadLabel.Visibility = HeadBox.Visibility = PresetLabel.Visibility = PresetBox.Visibility = filament ? Visibility.Visible : Visibility.Collapsed;
        var problem = Problem();
        if (problem != null) Say(SetupNote, problem, Colors2.Amber); else SetupNote.Text = "";
        // The picker folds away once there is a printer (and, for a filament, a preset) to work with; it opens
        // by itself while something still has to be chosen.
        var picker = Printer;
        SetupBox.Header = filament
            ? picker == null ? "Choose the printer, toolhead and preset"
            : $"{picker.Name}  ·  T{Head}  ·  {(Preset is { } chosen ? SlicerProfiles.Pretty(chosen) : "no preset yet")}"
            : picker == null ? "Choose the printer" : picker.Name;
        if (problem != null) SetupBox.IsExpanded = true;

        // The header: what, where, and how far along.
        var p = Printer;
        if (filament)
        {
            var loaded = p != null ? FilamentCheck.LoadedFor(p, Head) : null;
            Header.Text = Preset is { } pr ? SlicerProfiles.Pretty(pr) : "Calibrate a filament";
            var finish = Preset is { } fp ? CalibrationWizard.FinishOf(fp, SlicerProfiles.FilamentType(fp)) : Finish.Basic;
            SubHeader.Text = string.Join(" · ", new[]
            {
                p?.Name, p != null ? $"T{Head}" : null, loaded is { Empty: false } ? loaded.Text : null,
                finish == Finish.Silk ? "tuned for shine" : finish == Finish.Matte ? "tuned for an even matte" : null,
            }.OfType<string>());
            Swatch.Fill = loaded?.Color;
            Swatch.Visibility = loaded?.Color != null ? Visibility.Visible : Visibility.Collapsed;
            var done = DoneSteps;
            var required = CalibrationWizard.Steps.Where(s => !CalibrationWizard.Optional(s)).ToList();
            var n = required.Count(done.Contains);
            // A value kept with Mark done was not tested, so all kept is not "Calibrated": the printer card counts
            // them the same way.
            var flat = Flat();
            var keptN = required.Count(s => done.Contains(s) && CalibrationStatus.Kept(s, flat));
            OverallBar.Value = (double)n / required.Count;
            OverallText.Text = n < required.Count ? $"{n} of {required.Count} done"
                              : keptN == 0 ? "Calibrated"
                              : $"{n - keptN} of {required.Count} tested, {keptN} kept";
        }
        else
        {
            Header.Text = $"Calibrate {p?.Name ?? "the printer"}";
            SubHeader.Text = "The first layer, the toolheads and the walls, for every filament on this printer";
            Swatch.Visibility = Visibility.Collapsed;
            var n = (ZDone() != null ? 1 : 0) + (AlignDone() != null ? 1 : 0);
            OverallBar.Value = n / 2.0;
            OverallText.Text = n == 2 ? "Calibrated" : $"{n} of 2 done";
        }

        DrawSteps();
        if (filament && AllDone() && !_showStep && _job == null && !_waiting && !_making) ShowSummary();
        else ShowStep();
    }

    void DrawSteps()
    {
        StepList.Children.Clear();
        if (!FilamentSide)
        {
            var z = ZDone();
            var a = AlignDone();
            StepList.Children.Add(StepRow(1, "First layer (Z offset)", z != null, _printerStep == PrinterStep.FirstLayer, z is { } d ? $"✓ {d:MMM d}" : "",
                () => ShowPrinterStep(PrinterStep.FirstLayer), first: true));
            StepList.Children.Add(StepRow(2, "Toolhead alignment", a != null, _align, a is { } ad ? $"✓ {ad:MMM d}" : "on the printer",
                () => ShowPrinterStep(PrinterStep.Align)));
            var w = PrinterDone(CalibrationKind.WallSpeed);
            StepList.Children.Add(StepRow(3, "Wall speed", w != null, _printerStep == PrinterStep.WallSpeed, w is { } wd ? $"✓ {wd:MMM d}" : "optional",
                () => ShowPrinterStep(PrinterStep.WallSpeed), last: true));
            return;
        }
        var done = DoneSteps;
        var dates = DoneDates;
        var flat = Flat();
        var summary = AllDone() && !_showStep && _job == null;
        for (var i = 0; i < CalibrationWizard.Steps.Length; i++)
        {
            var s = CalibrationWizard.Steps[i];
            var isDone = done.Contains(s);
            // A step marked done by keeping the preset's own value says "kept": it was not tested.
            var kept = CalibrationStatus.Kept(s, flat);
            var right = isDone ? (flat != null ? CalibrationWizard.ValueText(s, flat) : null)
                                 ?? (dates.TryGetValue(CalibrationWizard.KindOf(s), out var when)
                                        ? (kept ? $"kept {when:MMM d}" : $"✓ {when:MMM d}")
                                        : kept ? "kept" : "✓")
                      : CalibrationWizard.Optional(s) ? "optional" : "";
            var step = s;
            StepList.Children.Add(StepRow(i + 1, CalibrationWizard.Title(s), isDone, !summary && s == _step, right, () =>
            {
                if (step == _step && _showStep) return;
                CancelWaiting();
                _step = step;
                _job = null;
                _showStep = true;
                Refresh();
            }, first: i == 0, last: i == CalibrationWizard.Steps.Length - 1));
        }
    }

    void ShowPrinterStep(PrinterStep step)
    {
        if (_printerStep == step) return;
        CancelWaiting();
        _printerStep = step;
        _job = null;
        Refresh();
    }

    /// <summary>
    /// One step in the list: a numbered circle (a tick when done) on a rail that joins it to the next step, its name,
    /// and its value or state. The current step is lit and outlined.
    /// </summary>
    Border StepRow(int number, string title, bool done, bool current, string right, Action? click, bool enabled = true,
                   bool first = false, bool last = false)
    {
        var accent = (Brush)FindResource("AccentTextFillColorPrimaryBrush");
        var secondary = (Brush)FindResource("TextFillColorSecondaryBrush");
        var stroke = (Brush)FindResource("CardStrokeColorDefaultBrush");
        var circle = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
            Background = done ? Colors2.Green : Brushes.Transparent,
            BorderBrush = done ? Colors2.Green : current ? accent : stroke, BorderThickness = new Thickness(done ? 0 : 1.5),
            Child = new TextBlock
            {
                Text = done ? "✓" : number.ToString(Inv), FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = done ? (Brush)FindResource("TextOnAccentFillColorPrimaryBrush") : current ? accent : secondary,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        // The rail: a line down to the next step, behind the circle.
        var rail = new Grid { Width = 22 };
        if (!last)
            rail.Children.Add(new System.Windows.Shapes.Rectangle
            {
                Width = 2, Fill = stroke, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 18, 0, -10),
            });
        rail.Children.Add(circle);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(rail, 0);
        grid.Children.Add(rail);
        var name = new TextBlock
        {
            Text = title, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0),
            FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = enabled ? (Brush)FindResource("TextFillColorPrimaryBrush") : secondary,
        };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        var value = new TextBlock
        {
            Text = right, Foreground = done ? Colors2.Green : secondary, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = done ? FontWeights.SemiBold : FontWeights.Normal,
        };
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);
        // A full-width row (a Border, so it stretches), highlighted when current or under the mouse.
        var normal = current ? (Brush)FindResource("SubtleFillColorSecondaryBrush") : Brushes.Transparent;
        var row = new Border
        {
            Child = grid, Padding = new Thickness(8, 4, 10, 4), Margin = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(4),
            Background = normal, BorderThickness = new Thickness(1),
            BorderBrush = current ? stroke : Brushes.Transparent,
            ToolTip = !enabled ? "Not in the wizard yet: use the printer's own calibration on its screen." : done ? "Done. Click to do it again." : null,
        };
        if (enabled && click != null)
        {
            row.Cursor = System.Windows.Input.Cursors.Hand;
            row.MouseEnter += (_, _) => row.Background = (Brush)FindResource("SubtleFillColorSecondaryBrush");
            row.MouseLeave += (_, _) => row.Background = normal;
            row.MouseLeftButtonUp += (_, _) => click();
            System.Windows.Automation.AutomationProperties.SetName(row, $"Step {number}: {title}");
        }
        return row;
    }

    /// <summary>The unsaved test for this step made earlier (here, or in Tools → One test), to carry on with.</summary>
    CalibrationJob? EarlierJob()
    {
        if (Printer is not { } p) return null;
        var kind = Kind;
        return Calibration.Jobs()
            .Where(j => j.Saved == null && j.Kind == kind && j.Printer == p.Name && j.Made > DateTime.Now.AddDays(-7)
                        && (j.Printed != null || File.Exists(j.Gcode))      // reading a printed one needs no file
                        && (kind == CalibrationKind.ZOffset ? j.Sheet : kind == CalibrationKind.WallSpeed || j.Filament == Preset && j.Head == Head)
                        && (!InSlicer || j.SlicerMode != null))
            .OrderByDescending(j => j.Made).FirstOrDefault();
    }

    Phase Now()
    {
        if (_making || _measuring) return Phase.Making;
        if (_waiting) return Phase.Waiting;
        if (_job is not { } j) return Phase.SetUp;
        if (j.Printed == null) return Phase.Ready;
        return IsPrinting(j) ? Phase.Printing : Phase.Read;
    }

    /// <summary>The test is on the printer now (printing or paused).</summary>
    bool IsPrinting(CalibrationJob j) =>
        JobPrinter is { HasJob: true } p && J.Str(p.Status("print_stats")?["filename"]) is { } f
        && f.EndsWith(Path.GetFileName(j.Gcode), StringComparison.OrdinalIgnoreCase);

    void ShowStep()
    {
        SummaryCard.Visibility = Visibility.Collapsed;
        StepCard.Visibility = Visibility.Visible;
        AlignButton.Visibility = Visibility.Collapsed;
        if (!FilamentSide && _align) { ShowAlign(); return; }
        _job ??= EarlierJob();
        var phase = Now();
        var problem = Problem();

        Checklist.Visibility = LiveBox.Visibility = PictureBox.Visibility = HowBox.Visibility = Visibility.Collapsed;
        ChoiceHint.Visibility = ChoiceList.Visibility = Upload.Visibility = AskButton.Visibility = Visibility.Collapsed;
        MeasureBox.Visibility = FitBox.Visibility = FitProfiles.Visibility = Visibility.Collapsed;
        MainButton.IsEnabled = SecondButton.IsEnabled = true;
        MainButton.Visibility = SecondButton.Visibility = Visibility.Visible;
        SkipButton.Visibility = Visibility.Collapsed;
        SecondButton.ToolTip = null;
        if (phase is not (Phase.Read or Phase.Printing)) Note.Text = "";

        StepTitle.Text = FilamentSide ? CalibrationWizard.Title(_step) + (CalibrationWizard.Optional(_step) ? " (optional)" : "")
            : Kind == CalibrationKind.WallSpeed ? "Wall speed (optional)" : "First layer (Z offset)";
        StepCount.Text = FilamentSide ? CalibrationWizard.Optional(_step) ? "" : $"STEP {Array.IndexOf(CalibrationWizard.Steps, _step) + 1} OF {CalibrationWizard.Steps.Count(s => !CalibrationWizard.Optional(s))}"
            : Kind == CalibrationKind.WallSpeed ? "" : "STEP 1 OF 3";
        DrawPhases(phase);
        Watch(phase is Phase.Ready or Phase.Printing or Phase.Read ? JobPrinter : null);

        switch (phase)
        {
            case Phase.SetUp:
                // A slicer test is made in the slicer: its bed reminder comes on the step where it is handed over.
                StepText.Text = Intro() + (InSlicer ? "" : BedFirst);
                MainButton.Content = InSlicer ? "Set it up in the slicer" : "Make and print";
                MainButton.IsEnabled = problem == null && (!InSlicer || MainWindow.SlicerTabView != null);
                if (InSlicer && MainWindow.SlicerTabView == null)
                    Say(Note, $"{SlicerProfiles.SlicerName} isn't set up in ForgeControl on this PC, so there's no Slicer tab.", Colors2.Amber);
                SecondButton.Content = "Mark done";
                SecondButton.Visibility = FilamentSide && _step != WizardStep.Fit ? Visibility.Visible : Visibility.Collapsed;   // fit has no value to keep
                SecondButton.ToolTip = FilamentSide ? "Keep the value the preset has now: it shows as kept, not tested" : null;
                SkipButton.Visibility = FilamentSide ? Visibility.Visible : Visibility.Collapsed;
                if (FilamentSide && Kind == CalibrationKind.PressureAdvance) ShowMeasure(problem);
                break;

            case Phase.Waiting:
                StepText.Text = "It's set up and sliced in the Slicer tab. Have a look at the preview, then click Use this test and print " +
                                $"(or Print in the slicer). It comes here, checks the printer, and prints on T{Head} as soon as the " +
                                "checks pass: there's no second click. It does not go into your Library." + BedFirst;
                MainButton.Content = "Use this test and print";
                SecondButton.Content = "Cancel";
                break;

            case Phase.Making when _measuring:
                StepText.Text = $"{Printer?.Name} is measuring pressure advance on T{Head}: it heats the nozzle and runs MultiACE's " +
                                "own measurement. It takes a few minutes and nothing is printed on the bed. The value is saved by itself " +
                                "when it's done.";
                MainButton.Visibility = SecondButton.Visibility = Visibility.Collapsed;
                break;

            case Phase.Making:
                StepText.Text = "Making the test print for this spool and toolhead…";
                MainButton.Visibility = Visibility.Collapsed;
                SecondButton.Content = "Cancel";
                break;

            case Phase.Ready:
                StepText.Text = $"Ready: about {Minutes(_job!.Minutes)} and {_job.Grams:0.#} g of filament on {_job.Printer} T{_job.Head}.";
                MainButton.Content = $"Print on {_job.Printer}";
                SecondButton.Content = "Set it up again";
                Checklist.Visibility = Visibility.Visible;
                RefreshChecks();
                break;

            case Phase.Printing:
                StepText.Text = "Printing. This pane follows it and shows it when it's done; you can carry on with other things meanwhile.";
                LiveBox.Visibility = Visibility.Visible;
                MainButton.Content = "It's done: read it";
                SecondButton.Content = "Set it up again";
                RefreshLive();
                break;

            case Phase.Read:
                ShowRead();
                break;
        }
        StepText.Text = NoBreak(StepText.Text);
        HowText.Text = NoBreak(HowText.Text);
    }

    /// <summary>
    /// Printer mode, step 2: the U1 lines its toolheads up with its own calibration, run from its screen. The panel
    /// opens that screen (the same one as the card's Screen button) and keeps the date it was done.
    /// </summary>
    void ShowAlign()
    {
        Checklist.Visibility = LiveBox.Visibility = PictureBox.Visibility = HowBox.Visibility = Visibility.Collapsed;
        ChoiceHint.Visibility = ChoiceList.Visibility = Upload.Visibility = AskButton.Visibility = Visibility.Collapsed;
        Phases.Children.Clear();
        Watch(null);
        StepTitle.Text = "Toolhead alignment";
        StepCount.Text = "STEP 2 OF 3";
        var p = Printer;
        var done = AlignDone();
        StepText.Text = NoBreak(
            "All four toolheads have to print in exactly the same place, or the colors in a multi-color print don't line " +
            "up. The U1 measures this itself with its own calibration. It runs from the printer's screen and is saved on " +
            "the printer, so it holds for every print. Do it after changing a nozzle or hotend, or when colors look shifted.\n\n" +
            "Open the printer's screen, run its toolhead calibration from its calibration settings, then come back here " +
            "and click It's done.\n\nIt needs the plate taken off. To leave the plate on, print the alignment test instead: you read " +
            "it by eye, and ForgeControl lines the toolheads up in everything it sends." + (done is { } d ? $" Last done {d:MMM d}." : ""));
        Note.Text = "";
        MainButton.Visibility = SecondButton.Visibility = AlignButton.Visibility = Visibility.Visible;
        AlignButton.IsEnabled = p is { IsKobra: false };
        SkipButton.Visibility = Visibility.Collapsed;
        SecondButton.ToolTip = null;
        MainButton.IsEnabled = p != null;
        SecondButton.IsEnabled = p != null;
        MainButton.Content = $"Open {p?.Name ?? "the printer"}'s screen";
        SecondButton.Content = "It's done";
    }

    void AlignMain()
    {
        if (Printer is not { } p) return;
        try { Process.Start(new ProcessStartInfo(p.WebUrl("screen/")) { UseShellExecute = true }); }
        catch (Exception ex) { Say(Note, "Couldn't open the printer's screen: " + PlainError.Text(ex), Colors2.Red); }
    }

    /// <summary>The printed test, for when the plate has to stay on.</summary>
    void Align_Click(object sender, RoutedEventArgs e) =>
        new GeneratorWindow(GeneratorKind.ToolheadAlign, printer: Printer) { Owner = Window.GetWindow(this) }.Show();

    void AlignDoneClick()
    {
        if (Printer is not { } p) return;
        App.Settings.ToolheadsAligned[p.Name] = DateTime.Now;
        App.Settings.Save();
        Log.Info($"Calibration wizard: toolhead alignment marked done on {p.Name}");
        Refresh();
        Say(Note, $"Noted: {p.Name}'s toolheads were aligned today.", Colors2.Green);
    }

    // ---- pressure advance measured by the printer ------------------------------------------------------

    /// <summary>
    /// The PA step's other way: MultiACE measures it in the nozzle (ACE_PA_CALIBRATE, as Measure PA in the Spools tab),
    /// no test print. Offered when the spool on this toolhead is one MultiACE knows (the result is stored on it).
    /// </summary>
    void ShowMeasure(string? problem)
    {
        MeasureBox.Visibility = Visibility.Visible;
        MeasureButton.Content = "Measure on the printer";
        var p = Printer;
        string? why = problem
            ?? (p is not { IsOnline: true } ? $"{p?.Name ?? "The printer"} is offline."
            : p.PrintState is "printing" or "paused" ? $"{p.Name} is printing: measure when it's done."
            : p.SpoolIdFor(Head) == null || p.NozzleKey == null ? $"The spool on T{Head} isn't one MultiACE knows (no RFID tag or spool record), so it has nowhere to keep the value. Print the test instead."
            : null);
        MeasureButton.IsEnabled = why == null;
        var spool = p != null ? p.SpoolPaFor(Head) : null;
        MeasureText.Text = "Faster: let the printer measure it. MultiACE runs its own measurement in the nozzle, takes a few " +
                           "minutes and prints nothing. The printed pattern is the one to trust for the sharpest corners; this " +
                           "is the quick way." +
                           (spool is { } s ? $" The spool has {s:0.####} now." : "") +
                           (why != null ? "\n" + why : "");
    }

    async void Measure_Click(object sender, RoutedEventArgs e)
    {
        if (Printer is not { } p || Preset is not { } preset || _measuring) return;
        var head = Head;
        if (p.SpoolIdFor(head) is not { } spoolId || p.NozzleKey is not { } nozzle) return;
        if (!p.CanStartPrint) { Say(Note, $"{p.Name} is busy: measure when it's idle.", Colors2.Amber); return; }
        var loaded = FilamentCheck.LoadedFor(p, head);
        var before = p.SpoolPaFor(head);
        _measuring = true;
        Refresh();
        Log.Info($"Calibration wizard: {p.Name} measuring pressure advance on T{head} ({preset})");
        try
        {
            await p.GcodeAsync($"ACE_PA_CALIBRATE HEAD={head} FORCE=1", timeoutSeconds: 30 * 60);
            await p.RefreshAceAsync();
            var pa = p.SpoolPaFor(head) ?? throw new InvalidOperationException("the printer finished but reported no value for this spool");
            var job = new CalibrationJob
            {
                Kind = CalibrationKind.PressureAdvance, Printer = p.Name, Head = head, Spool = loaded.Text, Filament = preset,
                SpoolId = spoolId, NozzleKey = nozzle, SpoolPa = before, Printed = DateTime.Now,
            };
            var value = pa.ToString("0.####", Inv);
            var name = OwnWrite(() => Calibration.SaveResult(job, "pressure_advance", value,
                                              $"measured by {p.Name} (MultiACE), PA {value}, T{head}, {DateTime.Now:yyyy-MM-dd}"));
            Log.Info($"Calibration wizard: {p.Name} measured PA {value} on T{head}, saved in {name}");
            _measuring = false;
            if (name != Preset)
            {
                if (PresetBox.Items.Cast<ComboBoxItem>().All(i => (string)i.Tag != name))
                    PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(name), Tag = name });
                PresetBox.SelectionChanged -= Preset_Changed;
                PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == name);
                PresetBox.SelectionChanged += Preset_Changed;
            }
            _job = null;
            _showStep = false;
            ForgetPreset();
            _step = NextStep();
            Refresh();
            var change = before is { } b && Math.Abs(b - pa) > 0.00005 ? $" (it was {b:0.####})" : "";
            Say(Note, $"Measured: pressure advance {value}{change}. Saved on the spool and in \"{SlicerProfiles.Pretty(name)}\". " +
                      "Next up: " + CalibrationWizard.Title(_step) + ".", Colors2.Green);
        }
        catch (Exception ex)
        {
            Log.Warn($"Calibration wizard: measuring PA on {p.Name} T{head} failed", ex);
            _measuring = false;
            Refresh();
            Say(Note, "The printer couldn't measure it: " + PlainError.Text(ex), Colors2.Red);
        }
    }

    /// <summary>
    /// Said before the click, not after it: a test that is ready prints at once, so the bed has to be clear already.
    /// The checks' own bed line shows only as the print starts, which is too late.
    /// </summary>
    const string BedFirst = "\n\nClear the bed first: when the checks pass, the print starts by itself, with no pause to clear it.";

    /// <summary>What the step's test is, before it's made.</summary>
    string Intro() => Kind switch
    {
        CalibrationKind.Temperature => "The slicer's temperature tower: 10 mm blocks, each 5 °C cooler going up, with the temperature on the side. " +
                                       "Temperature comes first because it changes everything else.",
        CalibrationKind.Flow => "The slicer's flow test: flat-topped blocks, each numbered with the flow change it tries. The right flow gives " +
                                "smooth, gap-free tops.",
        CalibrationKind.PressureAdvance => "The slicer's pressure advance pattern: rows of corners, each with its value printed above it. " +
                                           "The right value gives sharp corners and even walls.",
        CalibrationKind.ZOffset => Calibration.Describe(CalibrationKind.ZOffset),
        var k => Calibration.Describe(k),
    } + (Kind == CalibrationKind.WallSpeed ? WallNow() : "") + (InSlicer ? " It's set up and sliced in the Slicer tab with this spool's preset; you check the preview, then carry on here."
                  : FilamentSide ? " ForgeControl makes it here for this spool and toolhead, then prints it as soon as the checks pass."
                  : " ForgeControl makes it here with the spool on T0, then prints it as soon as the checks pass.");

    /// <summary>What the printer's profile skips now, for the wall speed step.</summary>
    string WallNow()
    {
        try
        {
            return Printer is { } p && SlicerProfiles.MachineFor(p) is { } m && WallSpeed.BandOf(SlicerProfiles.Flatten("machine", m)) is { } b
                ? $" {p.Name} skips {b.Min} to {(b.Max >= WallSpeed.NoTop ? "everything faster" : b.Max + " mm/s")} now{(PrinterDone(CalibrationKind.WallSpeed) == null ? ", which is Snapmaker's guess for every U1" : "")}." : "";
        }
        catch { return ""; }
    }

    void DrawPhases(Phase phase)
    {
        Phases.Children.Clear();
        var at = phase switch { Phase.SetUp or Phase.Waiting or Phase.Making => 0, Phase.Ready => 1, Phase.Printing => 1, _ => 2 };
        string[] names = ["Set up", "Print", "Read", "Save"];
        var accent = (Brush)FindResource("AccentTextFillColorPrimaryBrush");
        var secondary = (Brush)FindResource("TextFillColorSecondaryBrush");
        var stroke = (Brush)FindResource("CardStrokeColorDefaultBrush");
        for (var i = 0; i < names.Length; i++)
        {
            var done = i < at;
            var here = i == at;
            Phases.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(2), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 5, 0),
                Background = here ? accent : Brushes.Transparent,
                BorderBrush = here ? accent : done ? Colors2.Green : stroke, BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = (done ? "✓ " : "") + names[i], FontSize = 11,
                    FontWeight = here || done ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = here ? (Brush)FindResource("TextOnAccentFillColorPrimaryBrush") : done ? Colors2.Green : secondary,
                },
            });
        }
    }

    // ---- before printing: the checks ------------------------------------------------------------

    void RefreshChecks()
    {
        if (_job is not { } j) return;
        Checklist.Children.Clear();
        var p = JobPrinter;
        var loaded = p != null ? FilamentCheck.LoadedFor(p, j.Head) : null;
        var want = j.Kind == CalibrationKind.ZOffset ? null : ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(j.Filament));
        var checks = new List<(bool? Ok, string Text)>
        {
            p == null ? (false, $"{j.Printer} isn't one of this PC's printers any more")
            : p.CanStartPrint ? (true, $"{p.Name} is free")
            : (false, $"{p.Name} is busy ({p.StatusText}): it can print this when it's free"),
            loaded == null || loaded.Empty ? (false, $"T{j.Head} has no filament loaded")
            : want != null && ProjectConverter.MaterialOf(loaded.Type) != want ? (false, $"T{j.Head} has {loaded.Type}, but the test is for {want}")
            : (true, $"T{j.Head} has {loaded.Text}"),
            File.Exists(j.Gcode) ? (true, "The test is sliced for this toolhead") : (false, "The test's file is gone: set it up again"),
            (null, "Clear the bed, and give the plate a wipe if it's been handled"),
        };
        foreach (var (ok, text) in checks)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var mark = new TextBlock
            {
                Text = ok == true ? "✓" : ok == false ? "!" : "○", Width = 18, FontWeight = FontWeights.SemiBold,
                Foreground = ok == true ? Colors2.Green : ok == false ? Colors2.Amber : (Brush)FindResource("TextFillColorSecondaryBrush"),
            };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            Checklist.Children.Add(row);
        }
        MainButton.IsEnabled = checks.All(c => c.Ok != false);
    }

    // ---- while it prints ------------------------------------------------------------------------

    PrinterViewModel? JobPrinter => _job == null ? Printer : _printers.FirstOrDefault(p => p.Name == _job.Printer);

    void Watch(PrinterViewModel? p)
    {
        if (ReferenceEquals(p, _watched)) return;
        if (_watched != null) _watched.Changed -= OnPrinterChanged;
        _watched = p;
        if (p != null) p.Changed += OnPrinterChanged;
    }

    void OnPrinterChanged()
    {
        if (DateTime.Now - _lastLive < TimeSpan.FromSeconds(1)) return;
        _lastLive = DateTime.Now;
        Dispatcher.BeginInvoke(() =>
        {
            if (_job is not { } j || !IsLoaded) return;
            switch (Now())
            {
                case Phase.Ready: RefreshChecks(); break;
                case Phase.Printing: _wasPrinting = true; RefreshLive(); break;
                case Phase.Read when _wasPrinting:
                    // It just finished (or stopped): come forward to read it.
                    _wasPrinting = false;
                    var state = JobPrinter?.PrintState;
                    ShowStep();
                    if (state == "complete")
                    {
                        Say(Note, "The test is done. Take a look at it on the bed, then pick below.", Colors2.Green);
                    }
                    else if (state is "cancelled" or "error")
                        Say(Note, $"The test {(state == "error" ? "failed" : "was cancelled")}. If enough of it printed, read it; otherwise set it up again.", Colors2.Amber);
                    break;
            }
        });
    }

    void RefreshLive()
    {
        if (JobPrinter is not { } p) return;
        _wasPrinting = true;
        LiveBar.Value = p.Progress;
        LiveText.Text = string.Join(" · ", new[] { p.JobSubtitle, p.TimeLeftText, p.EtaText }.Where(s => !string.IsNullOrEmpty(s)));
    }

    // ---- reading it -----------------------------------------------------------------------------

    void ShowRead()
    {
        var j = _job!;
        StepText.Text = $"Look at it in good light, using the guide below, and {(j.Kind == CalibrationKind.WallSpeed ? "tick what you see" : "pick the best")}. Not sure? Ask Claude: it looks through " +
                        (JobPrinter?.HasUsbCamera == true ? "both of the printer's cameras" : "the printer's camera") + " for you.";
        // The picture from just before the bed lowered, when it's of this print.
        if (JobPrinter?.FinishPicture is { } pic && j.Printed is { } printed && pic.At > printed)
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(pic.Bytes);
                img.EndInit();
                FinishImage.Source = img;
                PictureBox.Visibility = Visibility.Visible;
            }
            catch { /* no picture */ }

        _test = j.SlicerMode != null ? new SlicerTest(j.SlicerMode, j.TestStart, j.TestEnd, j.TestStep) : null;
        HowText.Text = _test != null
            ? CalibrationWizard.HowToRead(_step, _test, CalibrationWizard.FinishOf(j.Filament, SlicerProfiles.FilamentType(j.Filament)))
            : CalibrationWindow.What(j);
        HowBox.Visibility = Visibility.Visible;
        HowBox.IsExpanded = true;

        var choices = _test != null ? CalibrationWizard.Choices(_test, j.BaseFlow) : CalibrationWizard.JobChoices(j);
        ChoiceList.Children.Clear();
        _picked = null;
        // The choices whose pick sets a value the preset holds can say which one it has now. Compare what the pick
        // SAVES with the preset: a flow patch's number (1–9) is not the flow ratio it saves.
        var comparable = Kind is CalibrationKind.Temperature or CalibrationKind.Flow or CalibrationKind.FlowFine or CalibrationKind.PressureAdvance;
        foreach (var c in choices)
        {
            var pick = comparable ? (_test != null ? CalibrationWizard.Result(_step, c.Value, j.FirstLayerExtra) : CalibrationWizard.JobResult(j, c.Value)) : null;
            var isNow = pick is { } saved && double.TryParse(saved.Value.TrimEnd('%'), NumberStyles.Float, Inv, out var saves)
                        && NowInPreset(j, saved.Key) is { } old && Math.Abs(old - saves) < 1e-6;
            var radio = new RadioButton
            {
                Content = new TextBlock { Text = c.Label + (isNow ? "  (now in the preset)" : ""), TextWrapping = TextWrapping.Wrap },
                GroupName = "Pick", Tag = c.Value, Style = (Style)FindResource("ChoiceCard"),
            };
            radio.Checked += (_, _) => Pick(c.Value);
            ChoiceList.Children.Add(radio);
        }
        ChoiceHint.Text = j.Kind switch
        {
            CalibrationKind.Temperature or CalibrationKind.Cooling or CalibrationKind.Retraction => "Top block first, as you hold the tower:",
            CalibrationKind.MaxFlow => "From the top down, where it first went bad:",
            CalibrationKind.ZOffset => "How most of the sheet looks:",
            CalibrationKind.PressureAdvance => "The number over the best corners:",
            CalibrationKind.FlowFine => "The smoothest top, in this finer range:",
            CalibrationKind.Ironing => "The smoothest ironed top:",
            CalibrationKind.Fit => "The cleanest, straightest underside:",
            CalibrationKind.WallSpeed => "Top block first. Tick every block that shows lines on any side:",
            _ => "The best block:",
        };
        ChoiceHint.Visibility = ChoiceList.Visibility = Visibility.Visible;
        AskButton.Visibility = Visibility.Visible;
        MainButton.Content = ForPrinter(j.Kind) ? "Save to the printer profile" : "Save to the preset";
        MainButton.IsEnabled = false;
        SecondButton.Content = "Print it again";
        if (j.Kind == CalibrationKind.Fit) ShowFit();
        if (j.Kind == CalibrationKind.WallSpeed) ShowWalls(j);
    }

    // ---- wall speed: tick every block with lines -----------------------------------------------------

    void ShowWalls(CalibrationJob j)
    {
        CheckBox Tick(string text, int speed)
        {
            var t = new CheckBox { Content = text, Tag = speed, Margin = new Thickness(4, 0, 0, 2) };
            t.Click += (_, _) =>
            {
                // "None" and the blocks rule each other out.
                if (t.IsChecked == true)
                    foreach (var o in WallTicks().Where(o => (int)o.Tag == 0 != (speed == 0))) o.IsChecked = false;
                WallsChanged();
            };
            return t;
        }
        for (var i = j.Speeds.Count - 1; i >= 0; i--)
            ChoiceList.Children.Add(Tick($"{j.Speeds[i].Speed} mm/s{(i == 0 ? "  (bottom)" : i == j.Speeds.Count - 1 ? "  (top)" : "")}", j.Speeds[i].Speed));
        ChoiceList.Children.Add(Tick("None: every block is smooth", 0));
    }

    IEnumerable<CheckBox> WallTicks() => ChoiceList.Children.OfType<CheckBox>();

    /// <summary>The speeds ticked as showing lines (empty for "None"), or null when nothing is ticked yet.</summary>
    List<int>? BadWalls()
    {
        var on = WallTicks().Where(t => t.IsChecked == true).Select(t => (int)t.Tag).ToList();
        return on.Count == 0 ? null : on.Where(s => s > 0).ToList();
    }

    void WallsChanged()
    {
        MainButton.IsEnabled = false;
        if (_job is not { } j || BadWalls() is not { } bad) { Note.Text = ""; return; }
        try
        {
            Say(Note, "Saves: " + WallSpeed.Work(j.Speeds, bad).Shown + ".", (Brush)FindResource("TextFillColorPrimaryBrush"));
            MainButton.IsEnabled = true;
        }
        catch (InvalidOperationException e) { Say(Note, e.Message, Colors2.Amber); }
    }

    // ---- fit and bridges: calipers, a bridge, and the print profiles to put it in ---------------------

    static readonly (string Label, string Hint)[] FitFields =
    [
        ("Block, left to right", "near the top"), ("Block, front to back", "near the top"),
        ("Small hole", "front left, widest reading"), ("Large hole", "back right, widest reading"),
        ("Bottom edge, left to right", "with the jaws at the very bottom"),
    ];
    readonly List<TextBox> _fitBoxes = new();
    string? _fitFor;

    void ShowFit()
    {
        FitBox.Visibility = FitProfiles.Visibility = Visibility.Visible;
        MainButton.Content = "Save to the print profiles";
        StepText.Text = "Measure the block with calipers and type in what they say, then turn the bridges over and pick the cleanest.";
        // Kept while the same test is shown: a refresh must not throw away what was typed.
        var typed = _fitFor == _job!.Id ? _fitBoxes.Select(b => b.Text).ToList() : new List<string>();
        var ticks = _fitFor == _job.Id ? FitTicks().ToDictionary(t => (string)t.Tag, t => t.IsChecked == true) : new Dictionary<string, bool>();
        _fitFor = _job.Id;
        FitGrid.Children.Clear();
        FitGrid.RowDefinitions.Clear();
        FitGrid.ColumnDefinitions.Clear();
        FitGrid.ColumnDefinitions.Add(new ColumnDefinition());
        FitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        _fitBoxes.Clear();
        for (var i = 0; i < FitFields.Length; i++)
        {
            FitGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new StackPanel { Margin = new Thickness(0, 0, 10, 8), VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(new TextBlock { Text = FitFields[i].Label, TextWrapping = TextWrapping.Wrap });
            label.Children.Add(new TextBlock { Text = FitFields[i].Hint, Style = (Style)FindResource("Small") });
            var box = new TextBox { Text = i < typed.Count ? typed[i] : "", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            System.Windows.Automation.AutomationProperties.SetName(box, FitFields[i].Label + ", " + FitFields[i].Hint);
            box.TextChanged += (_, _) => FitChanged();
            Grid.SetRow(label, i);
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 1);
            FitGrid.Children.Add(label);
            FitGrid.Children.Add(box);
            _fitBoxes.Add(box);
        }
        FitProfiles.Children.Clear();
        FitProfiles.Children.Add(new TextBlock { Text = "Print profiles to correct:", Style = (Style)FindResource("Small"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        var profiles = FitTest.Profiles(_job.Filament);
        foreach (var (name, from, take) in profiles)
        {
            var tick = new CheckBox
            {
                Tag = name, IsChecked = ticks.TryGetValue(name, out var was) ? was : take, Margin = new Thickness(0, 0, 0, 2),
                Content = new TextBlock { Text = name + (from != null ? $"  (measured with {SlicerProfiles.Pretty(from)})" : ""), TextWrapping = TextWrapping.Wrap },
            };
            tick.Click += (_, _) => FitChanged();
            FitProfiles.Children.Add(tick);
        }
        if (profiles.Count == 0)
            FitProfiles.Children.Add(new TextBlock
            {
                Text = "You have no print profiles of your own yet. The result is kept with the filament, and Tools → Process settings wizard uses it when you pick this filament there.",
                TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Small"),
            });
    }

    IEnumerable<CheckBox> FitTicks() => FitProfiles.Children.OfType<CheckBox>();

    /// <summary>The result from what is typed and picked, or what is still missing or wrong.</summary>
    (FitResult? Result, string? Problem) FitNow()
    {
        var v = _fitBoxes.Select(b => FitTest.Parse(b.Text)).ToList();
        for (var i = 0; i < v.Count; i++)
            if (v[i] == null && _fitBoxes[i].Text.Trim().Length > 0) return (null, $"{FitFields[i].Label}: type a size in mm, like 29.95.");
        if (v.Any(x => x == null)) return (null, null);
        var r = new FitReadings(v[0]!.Value, v[1]!.Value, v[2]!.Value, v[3]!.Value, v[4]!.Value);
        if (FitTest.Problem(r) is { } wrong) return (null, wrong);
        return _picked is { } p && _job is { } j && (int)p >= 1 && (int)p <= j.Bridges.Count ? (FitTest.Work(r, j.Bridges[(int)p - 1]), null) : (null, null);
    }

    void FitChanged()
    {
        if (_job?.Kind != CalibrationKind.Fit) return;
        var (result, problem) = FitNow();
        MainButton.IsEnabled = result != null && (!FitTicks().Any() || FitTicks().Any(t => t.IsChecked == true));
        if (problem != null) Say(Note, problem, Colors2.Amber);
        else if (result != null) Say(Note, "Saves: " + result.Shown + ".", (Brush)FindResource("TextFillColorPrimaryBrush"));
        else Note.Text = "";
    }

    void SaveFit(CalibrationJob job)
    {
        if (FitNow().Result is not { } result) return;
        var into = FitTicks().Where(t => t.IsChecked == true).Select(t => (string)t.Tag).ToList();
        var name = OwnWrite(() => Calibration.SaveFit(job, result, into));
        _job = null;
        _showStep = false;
        ForgetPreset();
        if (name != Preset)
        {
            if (PresetBox.Items.Cast<ComboBoxItem>().All(i => (string)i.Tag != name))
                PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(name), Tag = name });
            PresetBox.SelectionChanged -= Preset_Changed;
            PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == name);
            PresetBox.SelectionChanged += Preset_Changed;
            ForgetPreset();
        }
        _step = NextStep();
        Refresh();
        var note = $"Saved{(into.Count > 0 ? " in " + string.Join(", ", into) : " with the filament")}: {result.Shown}.";
        Say(Note, note, Colors2.Green);
        if (SummaryCard.Visibility == Visibility.Visible) SummaryNote.Text = note + " " + SummaryNote.Text;
    }

    void Pick(double v)
    {
        if (_job is not { } j) return;
        _picked = v;
        if (j.Kind == CalibrationKind.Fit) { FitChanged(); return; }
        var r = _test != null ? CalibrationWizard.Result(_step, v, j.FirstLayerExtra) : CalibrationWizard.JobResult(j, v);
        if (r is not { } result) { MainButton.IsEnabled = false; return; }
        Say(Note, ChangeLine(j, result), (Brush)FindResource("TextFillColorPrimaryBrush"));
        MainButton.IsEnabled = true;
    }

    /// <summary>
    /// The preset's own value now for a setting: a plain value, the first of a per-extruder list ("[235,235]"), a
    /// percentage without its sign, or null when the preset doesn't set it. The Z offset is the printer profile's, so
    /// the test's base is used for it.
    /// </summary>
    double? NowInPreset(CalibrationJob j, string key)
    {
        if (key == "z_offset") return j.BaseZ;
        if (Flat() is not { } flat) return null;
        try
        {
            var v = flat[key];
            var one = v is JsonArray a ? a.FirstOrDefault() : v;
            var text = one?.ToString().Trim().TrimEnd('%');
            return text != null && double.TryParse(text, NumberStyles.Float, Inv, out var n) ? n : null;
        }
        catch { return null; }
    }

    /// <summary>A setting's value the way its step says it: 235 °C, or a plain number.</summary>
    string ValueText(double v) => Kind == CalibrationKind.Temperature ? $"{v:0} °C" : v.ToString("0.####", Inv);

    /// <summary>
    /// What a pick does to the preset, next to what it holds now: "Preset now 230 °C → 235 °C (first layer 240 °C →
    /// 245 °C)". So the change is seen and understood before Save is clicked, not after.
    /// </summary>
    string ChangeLine(CalibrationJob j, (string Key, string Value, string Shown, string? ExtraKey, string? ExtraValue) r)
    {
        if (!double.TryParse(r.Value.TrimEnd('%'), NumberStyles.Float, Inv, out var next)) return "Saves: " + r.Shown;
        var now = NowInPreset(j, r.Key);
        if (now is not { } old) return $"Saves: {r.Shown} (the preset has no value for it yet).";
        var line = $"Preset now {ValueText(old)} → {ValueText(next)}";
        if (r.ExtraKey != null && r.ExtraValue != null && NowInPreset(j, r.ExtraKey) is { } oldExtra
            && double.TryParse(r.ExtraValue, NumberStyles.Float, Inv, out var extra))
            line += $" (first layer {ValueText(oldExtra)} → {ValueText(extra)})";
        if (Math.Abs(old - next) < 1e-6) return line + " — the same as now, so nothing changes.";
        return line + (Kind == CalibrationKind.Temperature ? "." : $" ({r.Shown}).");
    }

    // ---- all done -------------------------------------------------------------------------------

    void ShowSummary()
    {
        Watch(null);
        StepCard.Visibility = Visibility.Collapsed;
        SummaryCard.Visibility = Visibility.Visible;
        // The card has its own buttons; the step's must not stay under it.
        MainButton.Visibility = SecondButton.Visibility = SkipButton.Visibility = AskButton.Visibility = Visibility.Collapsed;
        var preset = Preset!;
        var flat = Flat();
        var done = DoneSteps;
        // A preset whose values were all kept with Mark done had nothing tested, so it isn't called calibrated.
        var keptN = CalibrationWizard.Steps.Count(s => !CalibrationWizard.Optional(s) && done.Contains(s) && CalibrationStatus.Kept(s, flat));
        SummaryTitle.Text = keptN == 0 ? $"{SlicerProfiles.Pretty(preset)} is calibrated"
                                      : $"{SlicerProfiles.Pretty(preset)} is set up";
        var finish = CalibrationWizard.FinishOf(preset, SlicerProfiles.FilamentType(preset));
        SummaryText.Text = "Every print sliced with this preset now uses these settings, in the Slicer tab and from the Library" +
                           (finish == Finish.Silk ? ", tuned for the brightest, most even shine." : finish == Finish.Matte ? ", tuned for an even matte face." : ".");
        SummaryGrid.Children.Clear();
        SummaryGrid.RowDefinitions.Clear();
        SummaryGrid.ColumnDefinitions.Clear();
        SummaryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SummaryGrid.ColumnDefinitions.Add(new ColumnDefinition());
        SummaryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var row = 0;
        foreach (var s in CalibrationWizard.Steps)
        {
            if (!done.Contains(s)) continue;
            SummaryGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // A kept value gets a dash, not a tick: it was not tested.
            var keptStep = CalibrationStatus.Kept(s, flat);
            var tick = new TextBlock
            {
                Text = keptStep ? "—" : "✓",
                Foreground = keptStep ? (Brush)FindResource("TextFillColorSecondaryBrush") : Colors2.Green,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 10, 2),
                ToolTip = keptStep ? "Kept from the preset, not tested" : null,
            };
            // Each step with the preset's note for it underneath: which test set the value, where, and when.
            var name = new StackPanel { Margin = new Thickness(0, 2, 16, 2) };
            name.Children.Add(new TextBlock { Text = CalibrationWizard.Title(s), Foreground = (Brush)FindResource("TextFillColorSecondaryBrush") });
            if (flat != null && CalibrationStatus.NoteOf(s, flat) is { } note)
                name.Children.Add(new TextBlock
                {
                    Text = note, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 0), ToolTip = note,
                });
            var value = new TextBlock { Text = (flat != null ? CalibrationWizard.ValueText(s, flat) : null) ?? "saved", Margin = new Thickness(0, 2, 0, 2), FontWeight = FontWeights.SemiBold };
            Grid.SetRow(tick, row);
            Grid.SetRow(name, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(name, 1);
            Grid.SetColumn(value, 2);
            SummaryGrid.Children.Add(tick);
            SummaryGrid.Children.Add(name);
            SummaryGrid.Children.Add(value);
            row++;
        }
        var last = DoneDates.Values.DefaultIfEmpty().Max();
        SummaryNote.Text = "Each value came from a test, or was kept as it was, and has a note in the preset saying which." +
                           (last == default ? "" : $" Last saved {last:MMM d}.") + " Click a step above to redo one.";
        // The optional tests still to do, one at a time; then the next spool.
        var extra = CalibrationWizard.Steps.Where(s => CalibrationWizard.Optional(s) && !done.Contains(s)).Cast<WizardStep?>().FirstOrDefault();
        ExtraButton.Content = extra is { } x ? $"{CalibrationWizard.Title(x)} test (optional)" : "Calibrate another spool";
        ExtraButton.Tag = extra;
    }

    void Extra_Click(object sender, RoutedEventArgs e)
    {
        if (ExtraButton.Tag is WizardStep extra)
        {
            _step = extra;
            _showStep = true;
            Refresh();
            return;
        }
        // Another spool: the next toolhead with filament that isn't calibrated yet, or just the next one.
        if (Printer is not { } p || HeadBox.Items.Count == 0) return;
        for (var k = 1; k <= HeadBox.Items.Count; k++)
        {
            var h = (HeadBox.SelectedIndex + k) % HeadBox.Items.Count;
            HeadBox.SelectedIndex = h;
            if (!FilamentCheck.LoadedFor(p, h).Empty && !AllDone()) break;
        }
    }

    void Done_Click(object sender, RoutedEventArgs e) => Host?.CloseWizard();

    // ---- buttons ---------------------------------------------------------------------------------

    async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (!FilamentSide && _align) { AlignMain(); return; }
        switch (Now())
        {
            case Phase.SetUp when InSlicer: await SetUpAsync(); break;
            case Phase.SetUp: await MakeAsync(); break;
            case Phase.Waiting: UseTest(); break;
            case Phase.Ready: await PrintAsync(); break;
            case Phase.Printing: _wasPrinting = false; ShowRead(); DrawPhases(Phase.Read); LiveBox.Visibility = Visibility.Collapsed; break;
            case Phase.Read: await SaveAsync(); break;
        }
    }

    void Second_Click(object sender, RoutedEventArgs e)
    {
        if (!FilamentSide && _align) { AlignDoneClick(); return; }
        switch (Now())
        {
            case Phase.SetUp:
            {
                // A filament step: keep the preset's own value and count the test as done, so a value that is already
                // good needs no print. Printer mode's first layer has nothing to keep.
                if (FilamentSide) { MarkDone(); return; }
                // On to the next step (an optional one is the last).
                var i = Array.IndexOf(CalibrationWizard.Steps, _step);
                if (i < CalibrationWizard.Steps.Length - 1) { _step = CalibrationWizard.Steps[i + 1]; _showStep = true; }
                else _showStep = false;
                break;
            }
            case Phase.Making: _cts?.Cancel(); break;
            case Phase.Waiting: break;
            default:
                if (_job != null) Calibration.Forget(_job);
                break;
        }
        CancelWaiting();
        _job = null;
        Refresh();
    }

    /// <summary>
    /// Marks the step done without a test: the preset keeps the value it has now, and a note records that, so the step
    /// counts as done here and on another PC. For a value that is already good, and for a spool that needs only some of
    /// the tests (the first layer belongs to the printer, not to a spool).
    /// </summary>
    void MarkDone()
    {
        if (Preset is not { } preset)
        {
            Say(Note, "Pick the preset for this spool first, then mark the test done.", Colors2.Amber);
            return;
        }
        var flat = Flat();
        // Cooling is the one test whose value can be in the preset and still do nothing: with the overhang fan switched
        // off, a kept fan speed never runs. Marking that done would hide a setting that is still to make.
        if (CalibrationStatus.KeyOf(_step) == "overhang_fan_speed"
            && CalibrationStatus.CoolingFanOff(flat) is { } off)
        {
            // The fan setting has one entry per nozzle type (Standard, High Flow), not one per toolhead, so say which
            // nozzle is off and never a T number: the row number is not a toolhead.
            var where = off.Nozzle.Length > 0 ? $"for the {off.Nozzle} nozzle " : "";
            var there = off.Nozzle.Length > 0 ? "on a toolhead with that nozzle" : "there";
            // A refusal, not a result: it says so first, and it is heavier than the other notes so it is not skimmed past.
            Say(Note, $"Not marked done: the overhang fan is switched off {where}in this preset, so a kept fan speed " +
                       $"would do nothing {there}. Print the test (it switches the fan on), or switch the fan on in the slicer first.",
                Colors2.Amber);
            Note.FontWeight = FontWeights.SemiBold;
            return;
        }
        var value = flat != null ? CalibrationWizard.RawText(_step, flat) : null;
        if (value == null)
        {
            Say(Note, $"The preset has no value for {CalibrationWizard.Title(_step)} yet, so there is nothing to keep. " +
                       "Print the test, or pick another step above.", Colors2.Amber);
            return;
        }
        var step = _step;
        try
        {
            var name = OwnWrite(() => Calibration.KeepValue(preset, CalibrationStatus.NoteKeyOf(step), value));
            if (name != preset)
            {
                // A built-in preset was copied: the rest of the steps go to the copy.
                if (PresetBox.Items.Cast<ComboBoxItem>().All(i => (string)i.Tag != name))
                    PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(name), Tag = name });
                PresetBox.SelectionChanged -= Preset_Changed;
                PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == name);
                PresetBox.SelectionChanged += Preset_Changed;
            }
            _job = null;
            _showStep = false;
            ForgetPreset();
            _step = NextStep();
            Refresh();
            var kept = (flat != null ? CalibrationWizard.ValueText(step, flat) : null) ?? value;
            Say(Note, $"Marked done: \"{SlicerProfiles.Pretty(name)}\" keeps {kept}. It shows as kept, not tested, so it " +
                      "does not count towards calibrated. " +
                      (AllDone() ? "Every step is done." : $"Next up: {CalibrationWizard.Title(_step)}."), Colors2.Green);
        }
        catch (Exception ex)
        {
            Log.Warn($"Calibration wizard: couldn't mark {CalibrationWizard.Title(step)} done", ex);
            Say(Note, "It wasn't marked done: " + PlainError.Text(ex), Colors2.Red);
        }
    }

    /// <summary>Leaves this step for later: it stays undone, and nothing in the preset is touched.</summary>
    void Skip_Click(object sender, RoutedEventArgs e)
    {
        var step = _step;
        var i = Array.IndexOf(CalibrationWizard.Steps, _step);
        if (i < CalibrationWizard.Steps.Length - 1) { _step = CalibrationWizard.Steps[i + 1]; _showStep = true; }
        else
        {
            // The last step (the optional one) is skipped: the finished card if everything else is done, and
            // otherwise the first step that is still to do. Without this the same step came back.
            _showStep = false;
            if (!AllDone()) _step = NextStep();
        }
        CancelWaiting();
        _job = null;
        Refresh();
        if (FilamentSide)
            Say(Note, $"Skipped for now: {CalibrationWizard.Title(step)} is still to do." +
                      (SummaryCard.Visibility == Visibility.Visible ? "" : $" Next up: {CalibrationWizard.Title(_step)}."),
                (Brush)FindResource("TextFillColorSecondaryBrush"));
    }

    // ---- setting up: the slicer's tests ---------------------------------------------------------------

    async Task SetUpAsync()
    {
        if (Problem() is { } problem) { Say(Note, problem, Colors2.Amber); return; }
        if (MainWindow.SlicerTabView is not { } slicer) return;
        var p = Printer!;
        try
        {
            var preset = Preset!;
            var flat = SlicerProfiles.Flatten("filament", preset);
            var (temp, low, high, _, _) = CalibrationWizard.PresetNumbers(flat);
            var material = ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(preset));
            _test = CalibrationWizard.TestFor(_step, material, CalibrationWizard.FinishOf(preset, SlicerProfiles.FilamentType(preset)), temp, low, high);
            var message = CalibrationWizard.Message(_test, Calibration.MachineFor(p), Calibration.BaseProcess, preset, Head);
            MainButton.IsEnabled = false;
            Say(Note, "Setting it up in the slicer…", (Brush)FindResource("TextFillColorSecondaryBrush"));
            MainWindow.TryShowSlicer();
            _waiting = true;
            SlicerView.CalibrationPrint = TakePrint;
            if (!await slicer.RequestCalibrationAsync(message))
            {
                CancelWaiting();
                Say(Note, "The slicer didn't answer. Is it open in the Slicer tab? Try again once it's there.", Colors2.Red);
                MainButton.IsEnabled = true;
                return;
            }
            Log.Info($"Calibration wizard: asked the slicer for {_test.Mode} ({_test.Start}..{_test.End}) with {preset} on {p.Name} T{Head}");
        }
        catch (Exception ex)
        {
            CancelWaiting();
            Say(Note, PlainError.Text(ex), Colors2.Red);
            MainButton.IsEnabled = true;
        }
    }

    void OnSlicerAnswer(bool ok, string info)
    {
        if (!_waiting) return;
        if (ok) { ShowStep(); return; }
        CancelWaiting();
        ShowStep();
        Say(Note, "The slicer couldn't set it up: " + info, Colors2.Red);
    }

    /// <summary>"Use this test and print": the slicer hands the sliced test over, as its Print would (it comes to TakePrint).</summary>
    void UseTest()
    {
        MainWindow.TryShowSlicer();
        if (MainWindow.SlicerTabView is not { } slicer || !slicer.RequestCalibrationPrint())
        {
            Say(Note, "The slicer isn't running in the Slicer tab. Set the test up again.", Colors2.Red);
            return;
        }
        MainButton.IsEnabled = false;
        Say(Note, "Taking the test from the slicer…", (Brush)FindResource("TextFillColorSecondaryBrush"));
        // No answer means the slicer took it (TakePrint moves on); a slicer too old for this says nothing at all.
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8));
            if (_waiting && !MainButton.IsEnabled)
            {
                MainButton.IsEnabled = true;
                Say(Note, "The slicer didn't hand it over. Click Print in the slicer instead.", Colors2.Amber);
            }
        });
    }

    void OnPrintFailed(string why)
    {
        if (!_waiting) return;
        MainButton.IsEnabled = true;
        Say(Note, string.IsNullOrEmpty(why) ? "The slicer couldn't hand it over yet. Try again in a moment." : why, Colors2.Amber);
    }

    void CancelWaiting()
    {
        _waiting = false;
        if (SlicerView.CalibrationPrint == TakePrint) SlicerView.CalibrationPrint = null;
    }

    /// <summary>The slicer's Print while we wait: the test, for this toolhead. True: it's ours.</summary>
    bool TakePrint(string sliced, string name)
    {
        if (!_waiting || _test == null || Printer is not { } p || Preset is not { } preset) return false;
        _waiting = false;
        SlicerView.CalibrationPrint = null;
        _ = TakeJobAsync(sliced, p, Head, preset, _test);
        return true;
    }

    async Task TakeJobAsync(string sliced, PrinterViewModel p, int head, string preset, SlicerTest test)
    {
        Say(Note, "Getting the test ready for T" + head + "…", (Brush)FindResource("TextFillColorSecondaryBrush"));
        try
        {
            var flat = SlicerProfiles.Flatten("filament", preset);
            var (_, _, _, extra, flow) = CalibrationWizard.PresetNumbers(flat);
            var loaded = FilamentCheck.LoadedFor(p, head);
            var job = new CalibrationJob
            {
                Kind = CalibrationWizard.KindOf(_step), SlicerMode = test.Mode, TestStart = test.Start, TestEnd = test.End, TestStep = test.Step,
                Printer = p.Name, Head = head, Spool = loaded.Text, Filament = preset, BaseFlow = flow, FirstLayerExtra = extra,
                SpoolId = p.SpoolIdFor(head), NozzleKey = p.NozzleKey, SpoolPa = p.SpoolPaFor(head),
            };
            var folder = Calibration.JobFolder(job);
            var final = Path.Combine(folder, ProjectStore.SafeName($"Calibration {job.Title} {SlicerProfiles.Pretty(preset)} T{head}") + ".gcode");
            await Task.Run(() =>
            {
                var plate = PlateImporter.Read([sliced]).FirstOrDefault() ?? throw new InvalidOperationException("The slicer handed over no sliced plate.");
                Directory.CreateDirectory(folder);
                GcodeRemap.OnHead(plate.GcodePath, final, head, Math.Max(4, p.Tools.Count));
            });
            job.Gcode = final;
            (job.Minutes, job.Grams) = Calibration.EstimatesOf(final);
            Calibration.Save(job);
            Log.Info($"Calibration wizard: {job.Title} test from the slicer ready for {p.Name} T{head} ({job.Minutes:0} min)");
            _job = job;
            Refresh();
            await PrintWhenReady();
        }
        catch (Exception ex)
        {
            Log.Warn("Calibration wizard: couldn't take the slicer's test", ex);
            Say(Note, "Couldn't get the test ready: " + PlainError.Text(ex), Colors2.Red);
        }
    }

    // ---- setting up: ForgeControl's own tests -----------------------------------------------------

    double MaxSpeed => Printer?.Status("toolhead")?["max_velocity"] is { } v && double.TryParse(v.ToString(), NumberStyles.Float, Inv, out var s) && s > 0 ? s : 500;

    async Task MakeAsync()
    {
        if (Problem() is { } problem) { Say(Note, problem, Colors2.Amber); return; }
        var p = Printer!;
        var head = Head;
        var kind = Kind;
        // The printer's own tests print with the spool on T0 and its preset (any filament shows the height).
        var preset = FilamentSide ? Preset : FilamentPicks.PresetFor(FilamentCheck.LoadedFor(p, 0)) ?? ProjectConverter.Filaments().FirstOrDefault();
        if (preset == null) { Say(Note, "There's no filament preset to print it with.", Colors2.Amber); return; }
        (double, double)? range = null;
        if (kind == CalibrationKind.MaxFlow)
        {
            var (from, to) = Calibration.FlowRange(ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(preset)), ProjectConverter.FeaturesOf(preset).Contains("High Speed"));
            range = (from, Math.Min(to, Math.Floor(MaxSpeed * 0.07)));
        }
        _making = true;
        _cts = new CancellationTokenSource();
        ShowStep();
        try
        {
            var status = new Progress<string>(s => Say(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            var job = await Calibration.PrepareAsync(kind, p.Name, Calibration.MachineFor(p), head, p.Tools.Count, FilamentCheck.LoadedFor(p, head).Text,
                                                     preset, null, range, status, _cts.Token, MaxSpeed, p.SpoolPaFor(head), NozzleSetup.Of(p));
            if (p.SpoolIdFor(head) is { } spool && p.NozzleKey is { } nozzle) { job.SpoolId = spool; job.NozzleKey = nozzle; Calibration.Save(job); }
            _job = job;
            _making = false;
            Refresh();
            await PrintWhenReady();
        }
        catch (OperationCanceledException) { _making = false; Refresh(); }
        catch (Exception ex)
        {
            _making = false;
            Log.Warn("Calibration wizard: couldn't make the test", ex);
            Refresh();
            Say(Note, "Couldn't make the test: " + PlainError.Text(ex), Colors2.Red);
        }
    }

    // ---- printing --------------------------------------------------------------------------------

    /// <summary>
    /// A test that is ready prints at once when the checks pass: the click that made it, or took it over from the
    /// slicer, is the consent. If a check fails, the step stays in Print with the checks and its own Print button.
    /// </summary>
    async Task PrintWhenReady()
    {
        if (_job is not { } job || Now() != Phase.Ready) return;
        RefreshChecks();
        if (!MainButton.IsEnabled)
        {
            Say(Note, $"One check still fails: fix it, then click Print on {job.Printer}.", Colors2.Amber);
            return;
        }
        await PrintAsync();
    }

    async Task PrintAsync()
    {
        RefreshChecks();
        if (!MainButton.IsEnabled || JobPrinter is not { } p || _job is not { } job) return;
        MainButton.IsEnabled = SecondButton.IsEnabled = false;
        Upload.Visibility = Visibility.Visible;
        try
        {
            var status = new Progress<string>(s => Say(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            // The pressure advance tests set their own value as they go: the spool's mustn't replace it.
            await PrintService.StartAsync(p, job.Gcode, status, new Progress<double>(v => Upload.Value = v),
                                          spoolPa: job.Kind != CalibrationKind.PressureAdvance, calibration: true);
            job.Printed = DateTime.Now;
            Calibration.Save(job);
            _wasPrinting = true;
            _pickedUp.Add(job.Id);
            Refresh();
            Say(Note, $"Started on {p.Name}: about {Minutes(job.Minutes)}.", Colors2.Green);
            Host?.ScrollTo(p.Name);   // the Printers tab, to watch it; this pane stays beside it
        }
        catch (Exception ex)
        {
            Say(Note, "It didn't start: " + PlainError.Text(ex), Colors2.Red);
            MainButton.IsEnabled = true;
        }
        finally
        {
            SecondButton.IsEnabled = true;
            Upload.Visibility = Visibility.Collapsed;
        }
    }

    // ---- saving ----------------------------------------------------------------------------------

    async Task SaveAsync()
    {
        if (_job is { Kind: CalibrationKind.WallSpeed } walls)
        {
            if (BadWalls() is not { } bad) return;
            try
            {
                var saved = WallSpeed.Save(walls, bad);
                _job = null;
                Refresh();
                Say(Note, $"Saved in \"{SlicerProfiles.Pretty(walls.Machine ?? "")}\": {saved.Shown}. Plates sliced from now on use it.", Colors2.Green);
            }
            catch (Exception ex)
            {
                Log.Warn("Calibration wizard: couldn't save the wall speeds", ex);
                Say(Note, "It wasn't saved: " + PlainError.Text(ex), Colors2.Red);
            }
            return;
        }
        if (_job is not { } job || _picked is not { } v) return;
        try
        {
            if (job.Kind == CalibrationKind.Fit) { SaveFit(job); return; }
            if (job.Kind == CalibrationKind.ZOffset)
            {
                var change = job.ZSteps[(int)Math.Round(v)];
                var z = ZLadder.Save(job, change);
                _job = null;
                Refresh();
                Say(Note, $"Saved: Z offset {z:0.###} mm in \"{SlicerProfiles.Pretty(job.Machine ?? "")}\". Plates sliced from now on use it. " +
                          (change != 0 ? "Print the test again to check: it should come out smooth and flat." : ""), Colors2.Green);
                return;
            }

            var r = _test != null && job.SlicerMode != null ? CalibrationWizard.Result(_step, v, job.FirstLayerExtra) : CalibrationWizard.JobResult(job, v);
            if (r is not { } result) return;
            var how = job.SlicerMode != null ? $"{job.Title.ToLowerInvariant()} test ({SlicerProfiles.SlicerName}'s)" : $"{job.Title.ToLowerInvariant()} test";
            var name = OwnWrite(() => Calibration.SaveResult(job, result.Key, result.Value, $"{how}, {result.Shown}, on {job.Printer} T{job.Head}, {DateTime.Now:yyyy-MM-dd}",
                                              result.ExtraKey, result.ExtraValue));
            var note = $"Saved in \"{SlicerProfiles.Pretty(name)}\": {result.Shown}.";
            // Pressure advance goes on the spool too, so the ACE uses it whenever it loads that spool.
            if (job.Kind == CalibrationKind.PressureAdvance && job.SpoolId is { } spool && job.NozzleKey is { } nozzle && JobPrinter is { IsOnline: true } jp
                && double.TryParse(result.Value, NumberStyles.Float, Inv, out var pa))
                try
                {
                    await jp.SetSpoolPressureAdvanceAsync(spool, nozzle, pa);
                    note += " Also on the spool.";
                }
                catch (Exception ex) { note += $" Not on the spool yet ({PlainError.Text(ex)})."; }
            // A built-in preset was saved as a new one of yours: the rest of the steps go there.
            if (name != Preset)
            {
                if (PresetBox.Items.Cast<ComboBoxItem>().All(i => (string)i.Tag != name))
                    PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(name), Tag = name });
                PresetBox.SelectionChanged -= Preset_Changed;
                PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == name);
                PresetBox.SelectionChanged += Preset_Changed;
            }
            _job = null;
            _showStep = false;
            ForgetPreset();
            _step = NextStep();
            Refresh();
            Say(Note, note + " Next up: " + CalibrationWizard.Title(_step) + ".", Colors2.Green);
            if (SummaryCard.Visibility == Visibility.Visible) SummaryNote.Text = note + " " + SummaryNote.Text;
        }
        catch (Exception ex)
        {
            Log.Warn("Calibration wizard: couldn't save", ex);
            Say(Note, "It wasn't saved: " + PlainError.Text(ex), Colors2.Red);
        }
    }

    // ---- asking Claude ----------------------------------------------------------------------------

    async void Ask_Click(object sender, RoutedEventArgs e)
    {
        if (_job is not { } j) return;
        AskButton.IsEnabled = false;
        try
        {
            var folder = Path.Combine(ClaudeWorkspace.Folder, "photos");
            Directory.CreateDirectory(folder);
            var pictures = new List<string>();
            // From every camera the printer has (its own, and a USB one when plugged in): the pictures from just before the
            // bed lowered, and fresh ones now. Two views of the part usually settle it with no phone photos.
            var jp = JobPrinter;
            if (jp?.FinishPicture is { } pic && j.Printed is { } printed && pic.At > printed)
            {
                var f = Path.Combine(folder, $"{j.Id}-finished-built-in.jpg");
                await File.WriteAllBytesAsync(f, pic.Bytes);
                pictures.Add(f);
                if (jp.FinishPictureUsb is { } usb)
                {
                    var u = Path.Combine(folder, $"{j.Id}-finished-usb.jpg");
                    await File.WriteAllBytesAsync(u, usb);
                    pictures.Add(u);
                }
            }
            if (jp is { IsOnline: true })
                foreach (var (camera, bytes) in await jp.CameraPicturesAsync())
                {
                    var f = Path.Combine(folder, $"{j.Id}-now-{camera}-{DateTime.Now:HHmmss}.jpg");
                    await File.WriteAllBytesAsync(f, bytes);
                    pictures.Add(f);
                }
            pictures.AddRange(Directory.EnumerateFiles(folder, j.Id + "-photo-*"));
            var cameras = jp?.HasUsbCamera == true ? "two cameras: the printer's own chamber camera (\"built-in\") and a USB camera (\"usb\"), which look from different places"
                                                   : "the printer's own chamber camera";
            var choices = ChoiceList.Children.OfType<ContentControl>().Select(r => (r.Content as TextBlock)?.Text ?? r.Content as string).OfType<string>().ToList();
            var prompt =
                $"Please help me read my {j.Title.ToLowerInvariant()} calibration test from ForgeControl's calibration wizard. Printer {j.Printer}, " +
                $"toolhead T{j.Head}, filament {SlicerProfiles.Pretty(j.Filament)}. Our goal is the best print quality this filament can give" +
                (CalibrationWizard.FinishOf(j.Filament, SlicerProfiles.FilamentType(j.Filament)) switch
                {
                    Finish.Silk => ": for this silk filament, the brightest, most even shine.",
                    Finish.Matte => ": for this matte filament, a perfectly even, smooth matte face.",
                    _ => ".",
                }) + "\n\nWhat the test is and what to look for:\n" + HowText.Text + "\n\n" +
                "The choices I can pick from: " + string.Join("; ", choices) + ".\n\n" +
                (pictures.Count > 0
                    ? "Pictures (open each with Read): " + string.Join(", ", pictures) + $". They're from {cameras}. \"finished\" ones were taken " +
                      "just before the bed lowered at the end of the print; \"now\" ones are from this moment (the bed may be lowered, so the part can " +
                      "be further away). Use every view: compare what each camera shows of the same part."
                    : "There are no pictures: ask me to describe the print.") + "\n\n" +
                "Please go through the print part by part against those checks, saying what you see and which way it's off. Then tell me which " +
                (j.Kind == CalibrationKind.WallSpeed ? "blocks to tick" : "choice to pick") + ", and why. If you can't tell from the pictures, say what photo would settle it. Don't change any settings or start prints: I'll " +
                "pick it in the wizard.";
            var shown = $"Read my {j.Title.ToLowerInvariant()} test ({j.Printer} T{j.Head}, {pictures.Count} picture{(pictures.Count == 1 ? "" : "s")})";
            if (Application.Current.MainWindow is MainWindow mw && mw.AskClaude(shown, prompt))
                Say(Note, "Asked Claude: the Claude panel took its place. Close it (✕ or the Claude button) and the wizard comes back; then pick the answer here.", (Brush)FindResource("TextFillColorSecondaryBrush"));
            else Say(Note, "The Claude panel couldn't take the question (is Claude set up, and not busy?).", Colors2.Amber);
        }
        catch (Exception ex) { Say(Note, "Couldn't ask Claude: " + PlainError.Text(ex), Colors2.Red); }
        finally { AskButton.IsEnabled = true; }
    }

    static string Minutes(double m) => m >= 60 ? $"{(int)(m / 60)} h {(int)(m % 60)} min" : $"{Math.Max(1, m):0} min";

    static void Say(TextBlock t, string text, Brush brush) { t.Text = NoBreak(text); t.Foreground = brush; t.FontWeight = FontWeights.Normal; }

    /// <summary>Keeps "5 °C" and "10 mm" on one line.</summary>
    static string NoBreak(string s) => s.Replace(" °C", " °⁠C").Replace("°C", "°⁠C").Replace(" mm", " mm");
}
