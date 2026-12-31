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
    public void The_cards_are_grouped_under_their_headings_in_order()
    {
        Assert.Equal(new[] { "Signs and gifts", "Games and music", "Organizing", "Around the house", "Parts", "Maps", "Photos" }, MakeWindow.Groups.Select(g => g.Heading));
        Assert.Equal(new[] { GeneratorKind.NamePlate, GeneratorKind.NameSign, GeneratorKind.Logo, GeneratorKind.Keyring, GeneratorKind.Ornament, GeneratorKind.QrSign, GeneratorKind.CookieCutter, GeneratorKind.Words },
            MakeWindow.Groups[0].Makes.Select(m => m.Kind));
        Assert.Equal(new[] { GeneratorKind.Bricks, GeneratorKind.Puzzle, GeneratorKind.Clicker, GeneratorKind.Mouthpiece }, MakeWindow.Groups[1].Makes.Select(m => m.Kind));
        Assert.Equal(new[] { GeneratorKind.Gridfinity, GeneratorKind.ToolTray, GeneratorKind.Drawer, GeneratorKind.Box, GeneratorKind.Jar, GeneratorKind.Spool },
            MakeWindow.Groups[2].Makes.Select(m => m.Kind));
        Assert.Equal(new[] { GeneratorKind.PhoneStand, GeneratorKind.ShelfLegs, GeneratorKind.Vase, GeneratorKind.Hook, GeneratorKind.Handle }, MakeWindow.Groups[3].Makes.Select(m => m.Kind));
        Assert.Equal(new[] { GeneratorKind.Fasteners, GeneratorKind.Gear, GeneratorKind.Bearing }, MakeWindow.Groups[4].Makes.Select(m => m.Kind));
        Assert.Equal(new[] { GeneratorKind.Map }, MakeWindow.Groups[5].Makes.Select(m => m.Kind));
        Assert.Equal(new[] { GeneratorKind.Painting, GeneratorKind.Lithophane, GeneratorKind.ColorPhoto, GeneratorKind.ColorLithophane, GeneratorKind.PhotoWall, GeneratorKind.ColorCard }, MakeWindow.Groups[6].Makes.Select(m => m.Kind));
        // The filament swatch stays on its own card in Tools, not here.
        Assert.DoesNotContain(MakeWindow.Groups.SelectMany(g => g.Makes), m => m.Kind == GeneratorKind.Swatch);
        Assert.Equal(33, MakeWindow.Groups.Sum(g => g.Makes.Length));
    }

    [Fact]
    public void A_lithophane_starts_fine_and_the_rest_standard()
    {
        Assert.Equal(Processes[1], MakeChoices.FirstProcess(GeneratorKind.Lithophane, Processes, null));
        Assert.Equal(Processes[2], MakeChoices.FirstProcess(GeneratorKind.Box, Processes, null));
    }

    [Fact]
    public void ForgeControls_own_presets_start_on_standard_too()
    {
        var own = ForgeControl.Services.ForgePresets.All.Select(p => p.Name).Order(StringComparer.Ordinal).ToList();   // 0.08 Extra Fine first
        Assert.Equal("0.20 Standard", MakeChoices.FirstProcess(GeneratorKind.Box, own, null));
        Assert.Equal("0.08 Extra Fine", MakeChoices.FirstProcess(GeneratorKind.ColorCard, own, null));
        // A converted or phone-sent project: the preset nearest its layer height, not the first in the list.
        Assert.Equal("0.20 Standard", ForgeControl.Services.ProjectConverter.DefaultProcess(0.2, own));
        Assert.Equal("0.16 Quality", ForgeControl.Services.ProjectConverter.DefaultProcess(0.16, own));
        Assert.Equal("0.28 Draft", ForgeControl.Services.ProjectConverter.DefaultProcess(0.3, own));
        Assert.Equal("0.20mm Mine", ForgeControl.Services.ProjectConverter.DefaultProcess(0.2, ["Mine", "0.20mm Mine"]));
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
