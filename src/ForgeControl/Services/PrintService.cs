using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>What one toolhead is fed with right now, per MultiACE.</summary>
public sealed record LoadedFilament(int Ace, int Slot, bool Empty, string Type, string Text, Brush? Color);

/// <summary>A needed filament compared with what's loaded: ✓ / ⚠ / ✗.</summary>
public sealed record FilamentMatch(FilamentInfo Needed, LoadedFilament Loaded, bool Ok, string Verdict, Brush VerdictBrush);

public static class FilamentCheck
{
    public static LoadedFilament LoadedFor(PrinterViewModel p, int tool)
    {
        // A Kobra (Rinkhals): the slicer's tool goes to the gate ttg_map points at. Never MultiACE's slot code.
        if (p.IsKobra)
        {
            if (tool < 0 || p.Mmu is not { } mmu || mmu.GateForTool(tool) is not int gateIndex
                || mmu.Gates.ElementAtOrDefault(gateIndex) is not { } mmuGate)
                return new LoadedFilament(-1, Math.Max(0, tool), true, "", "Empty", null);
            var usable = mmuGate.Loaded && mmuGate.HasFilament;
            var gateText = mmuGate.Empty ? "Empty" : mmuGate.Unknown ? "Unknown filament" : mmuGate.Display;
            return new LoadedFilament(gateIndex / 4, gateIndex % 4, !usable, usable ? mmuGate.Material : "", gateText,
                                      usable ? Colors2.FromHex(mmuGate.ColorHex) : null);
        }
        var ace = p.Ace;
        // No ACE on this printer: filament is loaded by hand, and the printer keeps its own record per head.
        if ((ace?["aces"] as JsonArray) is not { Count: > 0 })
            return tool >= 0 && tool < p.Tools.Count ? p.Tools[tool].PrinterFilament : new LoadedFilament(-1, tool, true, "", "Empty", null);
        int aceIdx = 0, slot = tool;
        string type = "", brand = "", sub = "";
        Brush? color = null;
        if ((ace?["head_source"] as JsonObject)?[tool.ToString()] is JsonObject src)
        {
            aceIdx = (int)(J.Num(src["ace_index"]) ?? 0);
            slot = (int)(J.Num(src["slot"]) ?? tool);
            type = J.Str(src["type"]) ?? "";
            brand = J.Str(src["brand"]) ?? "";
            sub = J.Str(src["subtype"]) ?? "";
            color = Colors2.FromHex(J.Str(src["color"]));
        }
        var unit = (ace?["aces"] as JsonArray)?.ElementAtOrDefault(aceIdx) as JsonObject;
        var slotObj = (unit?["slots"] as JsonArray)?.ElementAtOrDefault(slot) as JsonObject;
        // A new spool whose tag was read, in a slot still tied to the last one: the tag says what's in there now.
        var bound = p.SpoolForSlot(aceIdx, slot);
        var changed = SlotSpool.IsAnother(bound, J.Str(slotObj?["uid"]));
        if (changed) bound = null;
        if ((type.Length == 0 || changed) && J.Str(slotObj?["material"]) is { Length: > 0 } m)
        {
            type = m;
            sub = J.Str(slotObj?["subtype"]) ?? "";
            brand = J.Str(slotObj?["brand"]) ?? "";
            color = Colors2.FromRgbArray(slotObj?["color"]);
        }
        // A tracked spool's own record wins: it has the type ("High Speed Aurora") and colour as set for it, which an
        // OpenSpool tag can't carry and a factory tag often gets wrong.
        if (bound is { } spool && J.Str(spool["material"]) is { Length: > 0 } sm)
        {
            type = sm;
            sub = J.Str(spool["subtype"]) ?? "";
            brand = J.Str(spool["vendor"]) is { } sv && sv != "Generic" ? sv : brand;
            color = Colors2.FromHex("#" + (J.Str(spool["color"]) ?? "").TrimStart('#')) ?? color;
        }
        // Anycubic's own tags leave the brand blank: take it from the tracked spool, or from the tag's format.
        if (type.Length > 0 && brand.Length == 0)
            brand = J.Str(bound?["vendor"]) is { Length: > 0 } v && v != "Generic" ? v
                  : J.Str(slotObj?["tag_format"]) == "anycubic" ? "Anycubic" : "";
        var gate = J.Num(J.At(unit?["gate_status"], slot));
        var empty = gate == 0 || type.Length == 0;
        // A spool without a tag or hand-set info can't be matched, but it isn't empty either.
        var text = gate == 0 ? "Empty" : empty ? "Unknown filament (no tag)" : string.Join(" ", new[] { brand, type, sub is "Basic" ? "" : sub }.Where(s => s.Length > 0));
        return new LoadedFilament(aceIdx, slot, empty, type, text, empty ? null : color);
    }

    static double Distance(Color a, Color b) =>
        Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2));

    /// <summary>Slicers say "PET" where spools and MultiACE say "PETG".</summary>
    static string Material(string t) => t.Trim().ToUpperInvariant() switch { "PET" => "PETG", var x => x };

    public static FilamentMatch Compare(PrinterViewModel p, FilamentInfo f)
    {
        var now = LoadedFor(p, f.Tool);
        var need = Colors2.FromHex(f.Color);
        if (p.IsKobra) return CompareKobra(p, f, now, need);
        if (now.Empty) return new(f, now, false, "✗ Slot is empty", Colors2.Red);
        if (!string.Equals(Material(now.Type), Material(f.Type), StringComparison.OrdinalIgnoreCase))
            return new(f, now, false, $"⚠ Different material ({f.Type} needed)", Colors2.Amber);
        if (need != null && now.Color is SolidColorBrush nc && Distance(need.Color, nc.Color) > 70)
            return new(f, now, true, $"✓ {Material(now.Type)}, another color", Colors2.Green);   // the color is your choice
        return new(f, now, true, $"✓ {Material(now.Type)}", Colors2.Green);
    }

    /// <summary>
    /// A Kobra: the plate's filament against the gate its tool (ttg_map) points at, with the usual material rules and
    /// a sentence that names the gate. ForgeControl doesn't change the map yet.
    /// </summary>
    static FilamentMatch CompareKobra(PrinterViewModel p, FilamentInfo f, LoadedFilament now, SolidColorBrush? need)
    {
        var head = $"T{f.Tool}";
        if (p.Mmu is not { } mmu || mmu.GateForTool(f.Tool) is not int g || mmu.Gates.ElementAtOrDefault(g) is not { } gate)
            return new(f, now, false, $"{head} doesn't point at an ACE slot on this printer.", Colors2.Red);
        var slot = MmuState.SlotName(g);
        if (gate.Empty)
            return new(f, now, false, $"{head} points at {slot}, which is empty. Load it, or point {head} at another slot on the printer.", Colors2.Red);
        if (gate.UnknownStatus)
            return new(f, now, false, $"{head} points at {slot}, whose state the printer can't say (gate status {gate.Status.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}).", Colors2.Amber);
        if (!gate.HasFilament)
            return new(f, now, false, $"{head} points at {slot}, which has an unknown filament (no tag). Load it, or point {head} at another slot on the printer.", Colors2.Amber);
        if (!string.Equals(Material(gate.Material), Material(f.Type), StringComparison.OrdinalIgnoreCase))
            return new(f, now, false, $"{head} points at {slot}, which has {gate.Display}: different material ({f.Type} needed).", Colors2.Amber);
        if (need != null && now.Color is SolidColorBrush nc && Distance(need.Color, nc.Color) > 70)
            return new(f, now, true, $"{head} points at {slot}: ✓ {Material(now.Type)}, another color", Colors2.Green);
        return new(f, now, true, $"{head} points at {slot}: ✓ {Material(now.Type)}", Colors2.Green);
    }

    /// <summary>All filaments a set of plates needs, one per toolhead (the first plate that uses a toolhead wins).</summary>
    public static List<FilamentInfo> Union(IEnumerable<PlateInfo> plates) =>
        plates.SelectMany(p => p.Filaments).GroupBy(f => f.Tool).Select(g => g.First()).OrderBy(f => f.Tool).ToList();
}

/// <summary>The nozzle check: which nozzle each used head was sliced for, checked against the printer's real ones.</summary>
public sealed record NozzleVerdict(string? Refusal, string? Warning);

public static class NozzleCheck
{
    static readonly System.Text.RegularExpressions.Regex ToolLine =
        new(@"^\s*T(\d+)(?:\s|;|$)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The tools the gcode prints with (its T lines); T0 when it has none.</summary>
    public static List<int> UsedTools(string gcode)
    {
        var used = new SortedSet<int>();
        foreach (var line in File.ReadLines(gcode))
        {
            if (line.Length == 0 || line[0] == ';') continue;
            if (ToolLine.Match(line) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var t)) used.Add(t);
        }
        if (used.Count == 0) used.Add(0);
        return used.ToList();
    }

    /// <summary>One plain sentence for a wrong nozzle on a used head.</summary>
    public static string Sentence(int tool, Nozzle sliced, Nozzle head) =>
        $"This was sliced for a {sliced.Name} nozzle on T{tool}, but T{tool} has a {head.Name}. Re-slice it, or change the nozzle.";

    /// <summary>
    /// Refuses a used head with a different size, or High Flow gcode on a Standard head. Unused heads don't count.
    /// Standard gcode of the same size on a High Flow head is allowed with a note; unknown on either side lets it
    /// through with a warning line, not a refusal.
    /// </summary>
    public static NozzleVerdict Check(string gcode, PrinterViewModel p) => Check(gcode, p.Name, NozzleSetup.Of(p));

    /// <summary>The same check, with the printer's name and nozzles taken already (safe to call off the UI thread).</summary>
    public static NozzleVerdict Check(string gcode, string printerName, IReadOnlyList<Nozzle?>? nozzles)
    {
        if (!File.Exists(gcode)) return new(null, null);
        var gn = GcodeNozzles.Read(gcode);
        var used = UsedTools(gcode);
        if (gn.Count == 0)
            return new(null, $"The gcode doesn't say which nozzle it was sliced for; check the nozzles on {printerName} before printing.");
        string? warning = null;
        foreach (var t in used)
        {
            var sliced = gn.ForTool(t);
            if (sliced == null)
            {
                warning ??= $"The gcode doesn't say which nozzle T{t} was sliced for; check T{t} on {printerName} before printing.";
                continue;
            }
            var head = NozzleSetup.At(nozzles, t);
            if (head == null)
            {
                warning ??= $"The nozzle on T{t} of {printerName} is unknown; check it is the {sliced.Text} nozzle the gcode was sliced for.";
                continue;
            }
            if (!sliced.SameSize(head) || (sliced.HighFlow && !head.HighFlow)) return new(Sentence(t, sliced, head), warning);
            if (!sliced.HighFlow && head.HighFlow)
                warning ??= $"T{t} has a {head.Name} nozzle and this was sliced for a Standard {sliced.Name}. That's fine; it just won't print any faster.";
        }
        return new(null, warning);
    }
}

/// <summary>
/// Prints with the pressure advance the ACE keeps on each spool (per nozzle): the slicer writes the preset's value after
/// every toolchange (SET_PRESSURE_ADVANCE, for the active toolhead), which would override what the ACE set when the
/// spool loaded. Each of those lines gets the spool's value for the toolhead in use; toolheads without one keep the preset's.
/// </summary>
public static class SpoolPressureAdvance
{
    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    static readonly System.Text.RegularExpressions.Regex Tool = new(@"^T(\d+)\s*(;|$)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Toolhead → the spool's pressure advance, for the toolheads whose spool has one.</summary>
    public static Dictionary<int, double> MapFor(PrinterViewModel p)
    {
        var map = new Dictionary<int, double>();
        for (var h = 0; h < Math.Max(p.Tools.Count, 4); h++)
            try { if (p.SpoolPaFor(h) is { } v) map[h] = v; } catch { /* no ACE data for that head */ }
        return map;
    }

    /// <summary>The file's last line: which values it prints with, so a copy already on the printer can be checked.</summary>
    public static string Marker(IReadOnlyDictionary<int, double> map) =>
        "; ForgeControl: pressure advance from the ACE spools: " + string.Join(", ", map.OrderBy(kv => kv.Key).Select(kv => $"T{kv.Key} {kv.Value.ToString("0.####", Inv)}"));

    /// <summary>The lines with the spool values swapped in; <paramref name="replaced"/> counts the lines changed.</summary>
    public static IEnumerable<string> Rewrite(IEnumerable<string> lines, IReadOnlyDictionary<int, double> map, Action<int>? replaced = null)
    {
        var tool = -1;
        var n = 0;
        foreach (var line in lines)
        {
            if (line.Length > 1 && line[0] == 'T' && Tool.Match(line) is { Success: true } t) tool = int.Parse(t.Groups[1].Value, Inv);
            else if (line.StartsWith("SET_PRESSURE_ADVANCE ") && !line.Contains("EXTRUDER=") && map.TryGetValue(tool, out var v))
            {
                n++;
                yield return $"SET_PRESSURE_ADVANCE ADVANCE={v.ToString("0.####", Inv)} ; this spool's own, from the ACE";
                continue;
            }
            yield return line;
        }
        replaced?.Invoke(n);
        yield return Marker(map);
    }

    /// <summary>A copy (same file name, in a temp folder) with the spool values in, or null when nothing needed changing.</summary>
    public static string? WriteCopy(string gcode, IReadOnlyDictionary<int, double> map)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-pa", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, Path.GetFileName(gcode));
        var count = 0;
        using (var w = new StreamWriter(copy, false, new System.Text.UTF8Encoding(false)) { NewLine = "\n" })
            foreach (var line in Rewrite(File.ReadLines(gcode), map, n => count = n))
                w.WriteLine(line);
        if (count > 0) return copy;
        try { Directory.Delete(dir, true); } catch { /* temp */ }
        return null;
    }
}

/// <summary>Sends a project plate to a printer and starts it.</summary>
public static class PrintService
{
    public const string RemoteFolder = "ForgeControl";

    /// <summary>What our files start with on a Kobra, where they can't be in a folder of their own (<see cref="RemoteName"/>).</summary>
    const string KobraPrefix = "ForgeControl_";

    /// <summary>
    /// Where a gcode goes on the printer, relative to gcodes/: our own folder on a U1. A Kobra can't start a file in a
    /// folder (its Klipper takes any name with a "/" as a path from the top of its disk: "Unable to open file:
    /// /ForgeControl/x.gcode"), so there it goes straight into gcodes/, with our name in front so that it never
    /// replaces a file of yours.
    /// </summary>
    public static string RemoteName(bool kobra, string file)
    {
        var name = file.Replace('\\', '/').Split('/')[^1];
        return !kobra ? $"{RemoteFolder}/{name}" : name.StartsWith(KobraPrefix, StringComparison.OrdinalIgnoreCase) ? name : KobraPrefix + name;
    }

    /// <summary>A file name without what we put in front of it on a Kobra.</summary>
    public static string WithoutPrefix(string name) =>
        name.StartsWith(KobraPrefix, StringComparison.OrdinalIgnoreCase) && name.Length > KobraPrefix.Length ? name[KobraPrefix.Length..] : name;

    /// <summary>Is this file on a printer one that ForgeControl sent?</summary>
    public static bool IsOurs(string path) =>
        path.StartsWith(RemoteFolder + "/", StringComparison.OrdinalIgnoreCase)
        || !path.Contains('/') && path.StartsWith(KobraPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Uploads the gcode (unless the printer already has it), sets the toolheads to print as sliced
    /// (T0 → toolhead 0 …) and starts. Returns the file name on the printer.
    /// </summary>
    /// <param name="spoolPa">Use each spool's own pressure advance from the ACE (off for the pressure advance test, which sets its own).</param>
    /// <param name="options">Print options picked for this print (a client's pick); null = the printer's remembered options.</param>
    /// <param name="calibration">A calibration test: always "as the printer is set" (no print options sent).</param>
    public static async Task<string> StartAsync(PrinterViewModel p, string localGcode, IProgress<string>? status = null, IProgress<double>? upload = null,
                                                bool spoolPa = true, string? after = null, PrintOptionPrefs? options = null, bool calibration = false)
    {
        try
        {
            var remote = await StartCoreAsync(p, localGcode, status, upload, spoolPa, after, options, calibration);
            Log.Info($"Started {remote} on {p.Name}");
            return remote;
        }
        catch (Exception e)
        {
            Log.Warn($"Couldn't start {Path.GetFileName(localGcode)} on {p.Name}", e);
            throw;
        }
    }

    static async Task<string> StartCoreAsync(PrinterViewModel p, string localGcode, IProgress<string>? status, IProgress<double>? upload, bool spoolPa,
                                             string? after, PrintOptionPrefs? options, bool calibration)
    {
        if (!File.Exists(localGcode)) throw new FileNotFoundException("The plate's gcode file is missing from the project folder.");
        if (p.BedDrying) throw new InvalidOperationException($"A spool is drying on {p.Name}'s bed. Stop the drying (Dryer on its card) and take it off first.");
        var name = Path.GetFileName(localGcode);
        var remote = RemoteName(p.IsKobra, name);

        // Never print a gcode on a head with a different nozzle than it was sliced for; unknown lets it through with a warning.
        // Whole files can be large, so read the gcode off the UI thread (the nozzles are read here first).
        var nozzles = NozzleSetup.Of(p);
        var (kobra, kobraModel) = (p.IsKobra, p.KobraModel);
        var nozzle = kobra ? await Task.Run(() => KobraCheck.Check(localGcode, kobraModel, NozzleSetup.At(nozzles, 0)))
            : p.Features.NozzleCheck ? await Task.Run(() => NozzleCheck.Check(localGcode, p.Name, nozzles))
            : new NozzleVerdict(null, null);
        if (nozzle.Refusal != null) throw new InvalidOperationException(nozzle.Refusal);
        if (nozzle.Warning != null)
        {
            status?.Report(nozzle.Warning);
            Log.Warn($"{p.Name}: {nozzle.Warning}");
        }

        // Each toolhead prints with the pressure advance the ACE keeps on its spool, where it has one: the slicer's line
        // from the preset (written after every toolchange) would otherwise override it.
        var send = localGcode;
        var markers = new List<string>();
        var temp = new List<string>();
        try
        {
            // Lined up from a print (Calibration, The printer, Toolhead alignment): each toolhead's moves get its shift.
            if (!calibration && await ToolheadAlign.ForPrintAsync(p) is { } shifts)
            {
                status?.Report("Lining the toolheads up…");
                if (await Task.Run(() => ToolheadAlign.WriteCopy(send, shifts)) is { } lined)
                {
                    temp.Add(send = lined);
                    markers.Add(ToolheadAlign.Marker(shifts));
                }
                else Log.Warn($"{name} on {p.Name}: the toolheads weren't lined up, its layers aren't marked");
            }
            var map = spoolPa ? SpoolPressureAdvance.MapFor(p) : new Dictionary<int, double>();
            if (map.Count > 0)
            {
                status?.Report("Using each spool's own pressure advance…");
                var copy = await Task.Run(() => SpoolPressureAdvance.WriteCopy(send, map));
                if (copy != null) { temp.Add(send = copy); markers.Add(SpoolPressureAdvance.Marker(map)); }
            }
            // Files sliced with the slicer's built-in profiles get the OrcaSlicer line on the way, so the printer's screen shows
            // the print's picture (not the rabbit). The printer's copy is that line longer than the local file.
            var tag = await Task.Run(() => GcodeHeader.TagFor(send));
            // What to do with the filament when it finishes (Print window): one MultiACE command before the end marker.
            var tail = await Task.Run(() => AfterPrint.Placement(send, after));
            if (tail != null) Log.Info($"{name} on {p.Name}: when it finishes, {AfterPrint.Describe(after)}");
            var size = new FileInfo(send).Length + (tag?.Insert.Length ?? 0) + (tail?.Insert.Length ?? 0);

            status?.Report($"Checking {p.Name}…");
            // Same size, but the values could differ: the last lines say which spools' values and which shifts it has.
            // With an after-print step it's always sent again: a copy of the same size could carry another step.
            var same = tail == null && await p.FileSizeAsync(remote) == size
                       && (markers.Count == 0 || (await p.FileTailAsync(remote, 1024))?.TrimEnd().EndsWith(string.Join("\n", markers)) == true);
            if (!same)   // also replaces an earlier copy that was sent without the line
            {
                var mb = size / 1048576.0;
                await p.UploadAsync(send, remote, new Progress<double>(v =>
                {
                    upload?.Report(v);
                    status?.Report($"Sending the gcode to {p.Name}… {v * mb:0} of {mb:0} MB");
                }), tag, tail);
            }
            foreach (var marker in markers) Log.Info($"{name} on {p.Name}: {marker.TrimStart(';', ' ')}");
        }
        finally
        {
            foreach (var f in temp) try { Directory.Delete(Path.GetDirectoryName(f)!, true); } catch { /* temp */ }
        }
        if (!p.CanStartPrint) throw new MoonrakerException($"{p.Name} became busy");
        status?.Report("Setting toolheads to print as sliced…");
        await p.ResetToolMapAsync();
        // Calibration tests always use "as the printer is set"; a file with no flow-calibration step never gets flow
        // calibration on. The line itself goes out right before printer.print.start (StartPrintAsync).
        var prefs = calibration ? new PrintOptionPrefs() : PrintOptions.ForFile(options ?? PrintOptions.For(App.Settings, p.Name), localGcode);
        status?.Report($"Starting on {p.Name}…");
        await p.StartPrintAsync(remote, prefs, calibration);
        return remote;
    }
}
