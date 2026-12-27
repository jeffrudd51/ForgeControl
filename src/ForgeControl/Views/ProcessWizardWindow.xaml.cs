using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>The process settings wizard: layer height, what matters, strength and extras → a named the slicer process preset.</summary>
public partial class ProcessWizardWindow : Window
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    double _height = 0.20;
    string _suggested = "";
    bool _nameEdited, _ready;

    public ProcessWizardWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 20;   // taller than the screen: it scrolls
        foreach (var h in ProcessWizard.Heights)
        {
            var r = new RadioButton { Content = $"{h.ToString("0.00", Inv)} mm", GroupName = "Height", IsChecked = Math.Abs(h - _height) < 0.001 };
            var height = h;
            r.Checked += (_, _) => { _height = height; Changed(this, new RoutedEventArgs()); };
            HeightPanel.Children.Add(r);
        }
        FilamentBox.Items.Add(AnyFilament);
        try { foreach (var f in SlicerProfiles.UserNames("filament").Order(StringComparer.OrdinalIgnoreCase)) FilamentBox.Items.Add(f); }
        catch (Exception ex) { Log.Warn("Print profile wizard: couldn't list the filaments", ex); }
        FilamentBox.SelectedIndex = 0;
        _ready = true;
        Changed(this, new RoutedEventArgs());
    }

    const string AnyFilament = "Any filament";
    string Filament => FilamentBox.SelectedItem is string f && f != AnyFilament ? f : "";

    ProcessChoices Choices => new(
        _height,
        GoalQuality.IsChecked == true ? ProcessGoal.Quality : GoalFast.IsChecked == true ? ProcessGoal.Fast : ProcessGoal.Balanced,
        StrengthLight.IsChecked == true ? ProcessStrength.Light : StrengthStrong.IsChecked == true ? ProcessStrength.Strong : ProcessStrength.Standard,
        SupportsBox.IsChecked == true,
        BrimOff.IsChecked == true ? BrimChoice.Off : BrimAlways.IsChecked == true ? BrimChoice.Always : BrimChoice.Auto,
        IroningBox.IsChecked == true,
        Filament,
        ProcessWizard.MaxFlowOf(Filament).Limit,
        ProcessWizard.FitOf(Filament),
        _skip);

    // The wall speeds your printers skip, read once: the choices are worked out again on every click.
    readonly (int Min, int Max)? _skip = WallSpeed.BandForAll();

    void Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var c = Choices;
        FilamentNote.Text = c.Filament.Length == 0
            ? "Pick one to have the speeds worked out for how fast it melts. For prints that mix filaments, pick the one that melts slowest."
            : c.MaxFlow <= 0 ? $"{c.Filament} has no melting limit in its profile, so the usual speeds are used."
            : ProcessWizard.MaxFlowOf(c.Filament).Tested ? $"Its melting limit was tested: {c.MaxFlow.ToString("0.#", Inv)} mm³/s."
            : $"Its melting limit, {c.MaxFlow.ToString("0.#", Inv)} mm³/s, isn't tested yet. The Max speed step of the calibration wizard finds the real one.";
        var baseName = ProcessWizard.BaseFor(c);
        BaseText.Text = $"Built on {baseName}";
        try
        {
            var flat = SlicerProfiles.Flatten("process", baseName);
            var lines = ProcessWizard.BaseFacts(flat, c).Concat(ProcessWizard.Changes(c, flat).Select(x => x.Shown).Where(s => s.Length > 0));
            if (c.Fit != null) lines = lines.Append($"Measured with {c.Filament}: {c.Fit.Shown}");
            SummaryText.Text = string.Join("\n", lines.Select(l => "• " + l));
            SaveButton.IsEnabled = true;
            Note.Text = "";
        }
        catch (Exception ex)
        {
            SummaryText.Text = "";
            SaveButton.IsEnabled = false;
            Log.Warn($"Print profile wizard: couldn't read {baseName}", ex);
            Note.Text = SlicerProfiles.Exe == null
                ? "ForgeControl Slicer isn't set up on this PC, so there is nothing to build a print profile on. Run ForgeControl's setup again to put it back."
                : $"{SlicerProfiles.SlicerName}'s presets can't be read on this PC: {PlainError.Text(ex)}";
            Note.Foreground = Colors2.Red;
        }
        _suggested = ProcessWizard.SuggestedName(c);
        if (!_nameEdited) { NameBox.Text = _suggested; _nameEdited = false; }
    }

    void Name_Changed(object sender, TextChangedEventArgs e) => _nameEdited = NameBox.Text != _suggested;

    void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ProcessWizard.Save(NameBox.Text, Choices);
            Note.Text = $"Saved \"{NameBox.Text.Trim()}\" in {SlicerProfiles.SlicerName}'s process presets. Your other PCs get it too, and the Slicer tab picks it up by itself.";
            Note.Foreground = Colors2.Green;
        }
        catch (Exception ex)
        {
            Note.Text = PlainError.Text(ex);
            Note.Foreground = Colors2.Red;
        }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
