using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// Job 20: skip one part of a running print with Klipper's exclude_object. The parts come from the printer's own state;
/// every skip is checked against the printer again just before it is sent, and the only command sent is
/// <c>EXCLUDE_OBJECT NAME=&lt;name&gt;</c> with a name the printer listed and ForgeControl has checked.
/// </summary>
public static class SkipParts
{
    public const double ConfirmSeconds = 15;
    /// <summary>Half the side of the small square shown for a part whose polygon is missing or broken (mm).</summary>
    public const double SquareHalf = 2;

    public const string LastPart = "That's the last part: cancel the print instead.";
    public const string NotRunning = "The printer isn't printing now.";
    public const string Changed = "The print has changed since this window opened. Nothing was sent.";
    public const string Unknown = "The printer doesn't list that part.";
    public const string AlreadySkipped = "That part is already skipped.";
    public const string UnsafeName = "That part's name has characters that can't be sent to the printer.";
    public const string NotConfirmed = "The printer didn't confirm the skip.";
    public const string Late = "The printer hasn't answered yet. It may still skip the part: watch whether it turns gray.";

    /// <summary>One part as Klipper's exclude_object lists it: exact name, readable label, state and outline on the bed (mm).</summary>
    public sealed record Part(string Name, string Label, bool Printing, bool Skipped, IReadOnlyList<(double X, double Y)> Points)
    {
        public bool Drawable => Points.Count >= 3;
    }

    /// <summary>
    /// Which print is running: its file and its start. Start is Klipper's print_stats.start_time when it reports one,
    /// else the file's print_start_time (or job id) from the printer's file metadata; empty when neither is known.
    /// </summary>
    public sealed record PrintIdentity(string File, string Start)
    {
        public static readonly PrintIdentity None = new("", "");
        public bool IsPrint => File.Length > 0;
    }

    public sealed record Result(bool Ok, string Message);

    // ---- reading the printer's state -------------------------------------------------------------

    /// <summary>The parts from exclude_object's state, in the printer's order, with readable labels and any equal ones numbered.</summary>
    public static List<Part> Read(JsonObject? excludeObject)
    {
        var parts = new List<Part>();
        if (excludeObject == null) return parts;
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        if (excludeObject["excluded_objects"] is JsonArray ex)
            foreach (var e in ex)
                if (e?.ToString() is { Length: > 0 } s) skipped.Add(s);
        var current = excludeObject["current_object"]?.ToString() ?? "";
        var raw = new List<(string Name, List<(double X, double Y)> Points)>();
        if (excludeObject["objects"] is JsonArray objs)
            foreach (var o in objs)
            {
                if (o is not JsonObject po) continue;
                var name = po["name"]?.ToString() ?? "";
                if (name.Length == 0) continue;
                raw.Add((name, Outline(po)));
            }
        var labels = raw.Select(r => Label(r.Name)).ToList();
        var repeated = labels.GroupBy(l => l, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                             .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < raw.Count; i++)
        {
            var name = raw[i].Name;
            var label = labels[i];
            if (repeated.Contains(label))
            {
                seen.TryGetValue(label, out var n);
                seen[label] = ++n;
                label = $"{label} ({n})";
            }
            parts.Add(new Part(name, label, name == current, skipped.Contains(name), raw[i].Points));
        }
        return parts;
    }

    static readonly Regex IdCopy = new(@"_ID_\d+_COPY_\d+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex StlExt = new(@"\.STL", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex StlTag = new(@"_STL(?=$|_|\s)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Drop .STL, _ID_n_COPY_n and underscores: "patch_1.stl_id_0_copy_0" → "patch 1".</summary>
    public static string Label(string name)
    {
        var s = IdCopy.Replace(name, "");
        s = StlExt.Replace(s, "");
        s = StlTag.Replace(s, "");
        s = Spaces.Replace(s.Replace('_', ' '), " ").Trim();
        return s.Length > 0 ? s : name.Trim();
    }

    static List<(double X, double Y)> Outline(JsonObject part)
    {
        var pts = new List<(double X, double Y)>();
        if (part["polygon"] is JsonArray poly)
        {
            foreach (var node in poly)
            {
                if (node is JsonArray xy && xy.Count >= 2 && J.Num(xy[0]) is double x && J.Num(xy[1]) is double y) pts.Add((x, y));
                else { pts.Clear(); break; }
            }
        }
        if (pts.Count >= 3) return pts;
        // Missing or broken polygon: a small square at the centre; no centre either: listed but not drawn.
        if (part["center"] is JsonArray c && c.Count >= 2 && J.Num(c[0]) is double cx && J.Num(c[1]) is double cy)
            return new()
            {
                (cx - SquareHalf, cy - SquareHalf), (cx + SquareHalf, cy - SquareHalf),
                (cx + SquareHalf, cy + SquareHalf), (cx - SquareHalf, cy + SquareHalf),
            };
        return new();
    }

    /// <summary>
    /// The U1's plate for the map (only a U1 offers a skip). Not toolhead.axis_maximum: that's how far the head travels,
    /// 271 x 335 on a real U1, with the toolheads parked behind the plate.
    /// </summary>
    public static readonly (double MinX, double MinY, double MaxX, double MaxY) Bed = (0, 0, 270, 270);

    /// <summary>The parts as one line for Claude: "head (printing), base, tail (skipped)".</summary>
    public static string ListText(JsonObject? excludeObject) =>
        string.Join(", ", Read(excludeObject).Select(p => p.Label
            + (p.Printing ? " (printing)" : "") + (p.Skipped ? " (skipped)" : "")));

    /// <summary>
    /// The parts a name could mean: the one with that exact printer name, else those with that readable label, else those
    /// sharing it before numbering ("head" for "head (1)" and "head (2)"). A skip can't be undone, so more than one is
    /// for the person to settle, never a guess.
    /// </summary>
    public static List<Part> Resolve(IReadOnlyList<Part> parts, string text)
    {
        var q = text.Trim();
        if (q.Length == 0) return new();
        if (parts.FirstOrDefault(p => p.Name == q) is { } exact) return new() { exact };
        var labelled = parts.Where(p => string.Equals(p.Label, q, StringComparison.OrdinalIgnoreCase)).ToList();
        return labelled.Count > 0 ? labelled
            : parts.Where(p => string.Equals(Label(p.Name), q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    // ---- checks and the command ------------------------------------------------------------------

    static readonly Regex Safe = new(@"\A[A-Za-z0-9_.+()\-]+\z", RegexOptions.Compiled);

    /// <summary>Only letters, digits and _ . - + ( ): anything else is never sent to the printer.</summary>
    public static bool IsSafeName(string name) => name.Length > 0 && Safe.IsMatch(name);

    /// <summary>The one command ForgeControl sends. The name must already be checked with <see cref="WhyNot"/>.</summary>
    public static string CommandFor(string name) => $"EXCLUDE_OBJECT NAME={name}";

    public static bool IsSkipped(JsonObject? excludeObject, string name) =>
        (excludeObject?["excluded_objects"] as JsonArray)?.Any(x => x?.ToString() == name) == true;

    /// <summary>Which print is running now (see <see cref="PrintIdentity"/>).</summary>
    public static async Task<PrintIdentity> IdentityAsync(PrinterViewModel p)
    {
        var ps = p.Status("print_stats");
        var file = J.Str(ps?["filename"]) ?? "";
        if (file.Length == 0) return PrintIdentity.None;
        if (J.Num(ps?["start_time"]) is double st && st > 0) return new(file, "t" + st.ToString("R", CultureInfo.InvariantCulture));
        try
        {
            var meta = await p.Moonraker.CallAsync("server.files.metadata", new JsonObject { ["filename"] = file }, 5);
            if (J.Num(meta?["print_start_time"]) is double pst && pst > 0) return new(file, "t" + pst.ToString("R", CultureInfo.InvariantCulture));
            if (J.Str(meta?["job_id"]) is { Length: > 0 } id) return new(file, "j" + id);
        }
        catch { /* no metadata: the file name is all there is */ }
        return new(file, "");
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PrinterViewModel, Seen> LastSeen = new();
    sealed class Seen { public PrintIdentity Id = PrintIdentity.None; public double Seconds; }

    /// <summary>
    /// <see cref="IdentityAsync"/> for showing, asked once per print: the phone page reads its status every few seconds.
    /// The same file printed again starts its clock over, which asks again. A skip itself always asks the printer.
    /// </summary>
    public static async Task<PrintIdentity> ShownIdentityAsync(PrinterViewModel p)
    {
        var ps = p.Status("print_stats");
        var seconds = J.Num(ps?["total_duration"]) ?? 0;
        var seen = LastSeen.GetOrCreateValue(p);
        if (seen.Id.Start.Length > 0 && seen.Id.File == J.Str(ps?["filename"]) && seconds >= seen.Seconds) { seen.Seconds = seconds; return seen.Id; }
        seen.Id = await IdentityAsync(p);
        seen.Seconds = seconds;
        return seen.Id;
    }

    /// <summary>Why this part can't be skipped now, or null when it can. Everything is checked against the printer's state.</summary>
    public static string? WhyNot(JsonObject? excludeObject, JsonObject? printStats, string name, PrintIdentity openedOn, PrintIdentity current)
    {
        var state = J.Str(printStats?["state"]) ?? "";
        if (state is not ("printing" or "paused")) return NotRunning;
        if (current.File.Length == 0 || current.File != openedOn.File || current.Start != openedOn.Start) return Changed;
        if (!IsSafeName(name)) return UnsafeName;
        var parts = Read(excludeObject);
        var part = parts.FirstOrDefault(x => x.Name == name);
        if (part == null) return Unknown;
        if (part.Skipped) return AlreadySkipped;
        if (parts.Count(x => !x.Skipped) <= 1) return LastPart;
        return null;
    }

    /// <summary>
    /// Checks, sends the one command, then waits up to <paramref name="confirm"/> (15 s by default) for the printer to
    /// list the part in excluded_objects. Logs each skip that the printer confirmed.
    /// </summary>
    public static async Task<Result> SkipAsync(PrinterViewModel p, string name, PrintIdentity openedOn, TimeSpan? confirm = null, CancellationToken ct = default)
    {
        var current = await IdentityAsync(p);
        var why = WhyNot(p.Status("exclude_object"), p.Status("print_stats"), name, openedOn, current);
        if (why != null) return new(false, why);
        var label = Read(p.Status("exclude_object")).FirstOrDefault(x => x.Name == name)?.Label ?? name;
        var wait = confirm ?? TimeSpan.FromSeconds(ConfirmSeconds);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check() { if (IsSkipped(p.Status("exclude_object"), name)) done.TrySetResult(true); }
        p.Changed += Check;
        try
        {
            await p.GcodeAsync(CommandFor(name), 30);
            var until = DateTime.UtcNow + wait;
            while (!IsSkipped(p.Status("exclude_object"), name))
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) break;
                var tick = Task.Delay(left < TimeSpan.FromMilliseconds(200) ? left : TimeSpan.FromMilliseconds(200), ct);
                await Task.WhenAny(done.Task, tick);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (IsSkipped(p.Status("exclude_object"), name)) { Log.Warn($"{p.Name}: the skip was confirmed, its reply wasn't", e); }
        catch (MoonrakerException e) when (e.Message.EndsWith("timed out", StringComparison.Ordinal) || e.Message == "Disconnected")
        {
            // Sent, but no answer (a filament change or a heat-up holds the queue): Klipper can still run it.
            Log.Warn($"{p.Name}: no answer yet to skipping {name} in {current.File}", e);
            return new(false, Late);
        }
        catch (Exception e)
        {
            return new(false, $"The printer didn't take the skip: {e.Message}");
        }
        finally { p.Changed -= Check; }
        if (!IsSkipped(p.Status("exclude_object"), name)) return new(false, NotConfirmed);
        Log.Info($"{p.Name}: skipped part {name} in {current.File}");
        return new(true, $"{label} is skipped.");
    }
}
