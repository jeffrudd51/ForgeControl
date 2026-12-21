using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Filament swatch: an 80 × 40 mm card printed with the spool's filament and preset.</summary>
public sealed class SwatchMaker : Maker
{
    public SwatchMaker(IMakerHost host) : base(host) { }

    public override string WindowTitle => "Filament swatch";
    public override string Heading => "Filament swatch";
    public override string HeaderNote =>
        "An 80 × 40 mm card printed with this spool and its preset: its name and settings raised on top, the top ironed at its " +
        "own ironing flow, and steps from 0.4 to 2 mm along the bottom to show how see-through it is.";
    public override string HeadLabel => "Toolhead";
    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => Generators.SwatchProcess;

    public override void AddRows() { }

    public override List<GeneratedPart> Parts() =>
        Generators.Swatch(Host.Preset ?? throw new InvalidOperationException("Pick the spool's slicer preset.")).Parts;

    public override string TitleFor() => $"Swatch {SlicerProfiles.Pretty(Host.Preset ?? "")}";
}
