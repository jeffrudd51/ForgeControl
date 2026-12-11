using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

public class MakeWindowTests
{
    static readonly string[] Processes =
    [
        "0.08 Extra Fine @Snapmaker U1 (0.4 nozzle)",
        "0.12 Fine @Snapmaker U1 (0.4 nozzle)",
        "0.20 Standard @Snapmaker U1 (0.4 nozzle)",
    ];

    [Fact]
    public void A_lithophane_starts_fine_and_the_rest_standard()
    {
        Assert.Equal(Processes[1], MakeChoices.FirstProcess(GeneratorKind.Lithophane, Processes, null));
        Assert.Equal(Processes[2], MakeChoices.FirstProcess(GeneratorKind.Box, Processes, null));
    }

    [Fact]
    public void The_last_process_wins_when_it_is_still_installed()
    {
        Assert.Equal(Processes[1], MakeChoices.FirstProcess(GeneratorKind.Box, Processes, Processes[1]));
        // A preset that this PC no longer has: the make's own default.
        Assert.Equal(Processes[2], MakeChoices.FirstProcess(GeneratorKind.Box, Processes, "0.28 Draft @Other"));
        // 0.16 Optimal when 0.12 isn't installed.
        var noFine = new[] { Processes[0], "0.16 Optimal @Snapmaker U1 (0.4 nozzle)", Processes[2] };
        Assert.Equal(noFine[1], MakeChoices.FirstProcess(GeneratorKind.Lithophane, noFine, null));
    }

    [Fact]
    public void The_preset_line_says_what_is_not_calibrated()
    {
        // Only the temperature is tested: the rest of the wizard's steps are still to do.
        var done = new HashSet<WizardStep> { WizardStep.Temperature };
        Assert.Equal("Not calibrated: flow, fine flow, pressure advance, retraction, ironing, cooling.", MakeChoices.NotCalibratedText(done));
        // Nothing left: no line at all.
        Assert.Equal("", MakeChoices.NotCalibratedText(CalibrationWizard.Steps.Where(s => !CalibrationWizard.Optional(s)).ToHashSet()));
    }

    [Fact]
    public void The_height_warning_and_the_lying_option_know_a_tall_panel()
    {
        // A 4:3 picture 120 mm wide is 90 mm tall: it stands.
        Assert.Equal(90, MakeChoices.PanelHeight(120, 4, 3), 0);
        // A tall picture is capped at 260 mm, as Lithophane.Make caps it.
        Assert.Equal(260, MakeChoices.PanelHeight(120, 1, 3), 0);
        Assert.InRange(MakeChoices.PanelHeight(120, 3, 4), 150, 170);
    }
}
