namespace ForgeControl.Services;

/// <summary>
/// Features that are built and tested but switched off for now, so nothing in the app offers them. Set one to true to
/// bring it back, and put its lines back in HelpText, README.md and DESIGN.md.
/// </summary>
public static class FeatureSwitch
{
    /// <summary>The Convert window's Split to fit: cuts a model bigger than the bed into pieces.</summary>
    public static bool SplitToFit => false;

    /// <summary>Words on a model's "print it upright, then flip it for the words".</summary>
    public static bool FlipPrint => false;

    /// <summary>Make something's Photo to model: a photo made into a model by the 3D generator. Claude's own tools still use the generator.</summary>
    public static bool PhotoToModel => false;

    /// <summary>The Tools tab's Make something card, with its window of makes. The filament swatch is apart from it.</summary>
    public static bool MakeSomething => true;
}
