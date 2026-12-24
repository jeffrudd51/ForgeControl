using System.IO;
using ForgeControl.ViewModels;
using ForgeControl.Views;

namespace ForgeControl.Services;

/// <summary>Why a print that was asked for can't just start.</summary>
public enum QuickStop
{
    /// <summary>Nothing in the way.</summary>
    None,
    /// <summary>The printer is printing, paused, offline or moving filament: the plate can wait in its queue.</summary>
    Busy,
    /// <summary>A toolhead it prints from is empty or holds something else: your call.</summary>
    Filament,
    /// <summary>It can't print as it is (no such printer, no toolhead for a colour).</summary>
    Problem,
}

/// <summary><paramref name="Text"/>: why not, in a sentence; with nothing in the way, what's worth knowing (or "").</summary>
public sealed record QuickVerdict(PrinterViewModel? Printer, QuickStop Stop, string Text, Dictionary<int, int> Moves);

/// <summary>
/// Printing without a window: Print in the slicer. Everything was already chosen there, so nothing is asked again: it starts, or one sentence says what's in the way.
/// </summary>
public static class QuickPrint
{
    /// <summary>A plate just sliced in the slicer: for the printer whose profile it was sliced with.</summary>
    public static QuickVerdict ForSlicer(string gcode, IReadOnlyList<FilamentInfo> filaments, IEnumerable<PrinterViewModel> printers) =>
        ForSlicer(gcode, filaments, printers, SlicerProfiles.MachineFor);

    internal static QuickVerdict ForSlicer(string gcode, IReadOnlyList<FilamentInfo> filaments, IEnumerable<PrinterViewModel> printers,
                                           Func<PrinterViewModel, string?> profileOf)
    {
        var none = new Dictionary<int, int>();
        if (!File.Exists(gcode)) return new(null, QuickStop.Problem, "The sliced file is missing. Slice it again.", none);
        var machine = GcodeSettings.Read(gcode).Printer;
        var all = printers.ToList();
        var mine = machine.Length == 0 ? [] : all.Where(p => string.Equals(profileOf(p), machine, StringComparison.OrdinalIgnoreCase)).ToList();
        // A Kobra takes any plate sliced for its model, whatever the preset is called ("Anycubic Kobra S1 0.4 nozzle -
        // Copy"); its nozzle is checked before anything is sent.
        if (mine.Count == 0 && all.Any(p => p.IsKobra) && KobraCheck.ModelOf(ProjectConverter.GcodeSettings(gcode)) is { Length: > 0 } model)
            mine = all.Where(p => p.IsKobra && KobraCheck.ModelProblem(model, p.KobraModel) == null).ToList();
        if (mine.Count != 1)
            return new(null, QuickStop.Problem,
                machine.Length == 0 ? "The plate doesn't say which printer it was sliced for."
                : mine.Count == 0 ? $"None of your printers uses the profile {SlicerProfiles.Pretty(machine)}. Pick one of yours in the slicer, slice, and Print."
                : $"{string.Join(" and ", mine.Select(p => p.Name))} share the profile {SlicerProfiles.Pretty(machine)}, so it can't tell which one you mean. Give each its own in the slicer.",
                none);
        var nozzles = GcodeNozzles.Read(gcode);
        return WithAdvice(Check(mine[0], filaments, (tool, head) => nozzles.CanMove(tool, mine[0], head)), PrintAdvice.For(gcode));
    }

    /// <summary>Adds what's worth knowing about the plate itself to a print that can start.</summary>
    static QuickVerdict WithAdvice(QuickVerdict v, IReadOnlyList<string> advice)
    {
        if (v.Stop != QuickStop.None || advice.Count == 0) return v;
        var more = string.Join("; ", advice);
        return v with { Text = v.Text.Length > 0 ? $"{v.Text.TrimEnd('.')}; {more}." : $"Note: {more}." };
    }

    /// <summary>Whether these filaments can print on this printer as they are.</summary>
    /// <param name="canMove">Whether a colour with no toolhead of its own may print from this one (its nozzle).</param>
    internal static QuickVerdict Check(PrinterViewModel p, IReadOnlyList<FilamentInfo> filaments, Func<int, int, bool>? canMove = null)
    {
        var moves = new Dictionary<int, int>();
        var needed = filaments.OrderBy(f => f.Tool).ToList();
        var heads = PrintProjectWindow.HeadCount(p);
        if (p.IsKobra && needed.Count > 1) return new(p, QuickStop.Problem, KobraCheck.OneColour, moves);
        if (!p.CanStartPrint)
            return new(p, QuickStop.Busy, $"{p.Name} is {PrintProjectWindow.PrinterState(p).ToLowerInvariant()}.", moves);

        PrintProjectWindow.MoveExtras(p, needed, moves, canMove);
        FilamentInfo On(FilamentInfo f) => PrintProjectWindow.On(f, moves.TryGetValue(f.Tool, out var h) ? h : f.Tool);
        if (needed.FirstOrDefault(f => On(f).Tool >= heads) is { } extra)
            return new(p, QuickStop.Problem, $"{p.Name} has no toolhead free with {extra.Type} for colour {extra.Tool + 1}. Load it, or use fewer colours, and print again.", moves);

        var wrong = new List<string>();
        var notes = new List<string>();
        foreach (var f in needed)
        {
            var m = FilamentCheck.Compare(p, On(f));
            var head = $"T{On(f).Tool}";
            // A spool without a tag can't be checked: you loaded it, so it's only mentioned.
            if (m.Loaded.Empty && m.Loaded.Text.StartsWith("Unknown")) notes.Add($"{head}'s spool has no tag, so it wasn't checked");
            else if (m.Loaded.Empty) wrong.Add($"{head} is empty (it needs {f.Type})");
            else if (!m.Ok) wrong.Add($"{head} has {m.Loaded.Text}, and it needs {f.Type}");
        }
        if (wrong.Count > 0) return new(p, QuickStop.Filament, $"{p.Name}: {string.Join("; ", wrong)}.", moves);
        var shortOn = PrintProjectWindow.ShortSpools(p, needed, moves);
        if (shortOn.Count > 0) notes.Add($"{string.Join(", ", shortOn.Keys.Order().Select(h => $"T{h}"))} may run out before it ends");
        return new(p, QuickStop.None, notes.Count == 0 ? "" : $"Note: {string.Join("; ", notes)}.", moves);
    }
}
