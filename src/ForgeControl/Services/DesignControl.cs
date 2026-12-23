using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// Drives the Design tab of the slicer in the Slicer tab, for Claude: the slicer listens on a named pipe that only this
/// Windows user can open (<see cref="PipeName"/>, handed to it as ORCA_CAD_MCP) and takes one JSON-RPC request per
/// line, answering each with one line. Its commands are the Design tab's own (sketch, extrude, fillet, hole…), plus
/// commit_to_plate (the Commit to Plate button: the part goes to Prepare), show_design and new_design.
/// </summary>
public static class DesignControl
{
    /// <summary>The pipe the slicer started by this ForgeControl listens on (new each run).</summary>
    public static readonly string PipeName = $"forgecontrol-design-{Environment.ProcessId}-{Guid.NewGuid():N}";

    static readonly SemaphoreSlim One = new(1, 1);
    static int _id;

    /// <summary>Longest answer handed back to Claude, in characters (a big scene can describe itself at length).</summary>
    public const int MaxText = 30000;

    /// <summary>
    /// Runs each step (method and params) in order on one connection and returns their answers; stops at the first
    /// one the slicer refuses (its error is the last answer). <paramref name="wait"/>: how long to wait for the slicer
    /// to start listening. <paramref name="pipe"/>: another slicer's pipe (tests).
    /// </summary>
    public static async Task<List<(string Method, JsonNode? Result, string? Error)>> RunAsync(
        IReadOnlyList<(string Method, JsonNode? Params)> steps, TimeSpan wait, CancellationToken ct = default, string? pipe = null)
    {
        var done = new List<(string, JsonNode?, string?)>();
        await One.WaitAsync(ct);
        try
        {
            using var stream = await ConnectAsync(pipe ?? PipeName, wait, ct);
            var reader = new StreamReader(stream, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            foreach (var (method, prms) in steps)
            {
                var id = Interlocked.Increment(ref _id);
                var line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = prms?.DeepClone() ?? new JsonObject() }
                    .ToJsonString() + "\n";
                var bytes = Encoding.UTF8.GetBytes(line);
                await stream.WriteAsync(bytes, ct);
                await stream.FlushAsync(ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                var answer = await reader.ReadLineAsync(timeout.Token)
                             ?? throw new IOException("The slicer closed the connection.");
                var (result, error) = Parse(answer);
                done.Add((method, result, error));
                if (error != null) break;
            }
        }
        finally { One.Release(); }
        return done;
    }

    /// <summary>Whether a command can change the part (reading and measuring don't).</summary>
    public static bool Changes(string method) =>
        !new[] { "describe_", "query_", "measure", "mass_", "get_", "list_", "show_", "check_", "save_" }.Any(p => method.StartsWith(p, StringComparison.Ordinal));

    static readonly (byte R, byte G, byte B)[] BodyColors =
        [(235, 178, 70), (92, 160, 220), (120, 190, 110), (205, 90, 80), (170, 130, 210), (225, 225, 220)];

    /// <summary>
    /// A picture of the design from four sides (or a close-up), drawn here from the slicer's own shapes: the text for
    /// Claude with the picture's path in it. Throws when there's nothing solid yet, or the slicer is too old to say.
    /// </summary>
    public static async Task<string> PictureAsync(string folder, Sculpt.CloseUp? close, TimeSpan wait, string? pipe = null)
    {
        var bodies = Path.Combine(folder, "bodies");
        Directory.CreateDirectory(bodies);
        foreach (var old in Directory.GetFiles(bodies, "body-*.stl")) File.Delete(old);
        var done = await RunAsync([("save_meshes", new JsonObject { ["folder"] = bodies.Replace('\\', '/') })], wait, pipe: pipe);
        if (done[0].Error is { } error) throw new InvalidOperationException("The slicer couldn't show the design: " + error);
        var files = (done[0].Result?["files"] as JsonArray ?? []).Select(f => f!.ToString()).ToList();
        if (files.Count == 0) throw new InvalidOperationException("There's nothing solid in the design yet.");
        return await Task.Run(() =>
        {
            var parts = files.Select((f, i) => (Mesh: Sculpt.ReadStl(f), Color: BodyColors[i % BodyColors.Length])).ToList();
            var png = Path.Combine(folder, $"design-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
            const int panel = 480;
            Sculpt.SavePng(Sculpt.Render(parts, panel, close?.Center, close?.Size ?? 0), panel * 2, panel * 2, png);
            foreach (var old in Directory.GetFiles(folder, "design-*.png").OrderDescending().Skip(20)) File.Delete(old);
            var (min, max) = (parts.Select(p => p.Mesh.Min).ToList(), parts.Select(p => p.Mesh.Max).ToList());
            var size = FormattableString.Invariant($"{max.Max(m => m.X) - min.Min(m => m.X):0.0} × {max.Max(m => m.Y) - min.Min(m => m.Y):0.0} × {max.Max(m => m.Z) - min.Min(m => m.Z):0.0} mm");
            var loose = parts.Sum(p => p.Mesh.Pieces().Count) - parts.Count;
            return $"The part is {size}, {parts.Count} {(parts.Count == 1 ? "body" : "bodies")}." +
                   (loose > 0 ? $" CHECK: a body is in separate pieces ({loose} more than there are bodies): something isn't joined." : "") +
                   $"\nPreview: {png} (" + (close == null ? "top row: front, right side; bottom row: top, three-quarter view; grid lines 10 mm apart"
                       : FormattableString.Invariant($"close-up, {close.Size:0.#} mm across: front, right side; top, three-quarter view")) + "). Look at it: is it the part you meant?\n";
        });
    }

    /// <summary>A reply line → its result, or its error message.</summary>
    public static (JsonNode? Result, string? Error) Parse(string line)
    {
        JsonNode? reply;
        try { reply = JsonNode.Parse(line); }
        catch (Exception e) { return (null, "The slicer's answer wasn't JSON: " + e.Message); }
        if (reply?["error"] is JsonObject err)
            return (null, err["message"]?.ToString() ?? err.ToJsonString());
        var result = reply?["result"];
        // A command can be carried out and still say it didn't work ({"ok": false, "error": "…"}).
        if (result is JsonObject o && o["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var b) && !b)
            return (result, o["error"]?.ToString() is { Length: > 0 } why ? why : "The Design tab said it didn't work.");
        return (result, null);
    }

    static async Task<NamedPipeClientStream> ConnectAsync(string name, TimeSpan wait, CancellationToken ct)
    {
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(2000, ct);
                return pipe;
            }
            catch (Exception e) when (e is TimeoutException or IOException)
            {
                pipe.Dispose();
                if (DateTime.UtcNow >= until)
                    throw new InvalidOperationException("The slicer's Design tab isn't answering. Is the Slicer tab's slicer open?");
                await Task.Delay(1000, ct);
            }
        }
    }

    /// <summary>The answers as text for Claude: one line per step, cut short past <see cref="MaxText"/>.</summary>
    public static string Describe(List<(string Method, JsonNode? Result, string? Error)> done, int asked)
    {
        var sb = new StringBuilder();
        foreach (var (method, result, error) in done)
            sb.Append(method).Append(error != null ? " FAILED: " + error : ": " + (result?.ToJsonString() ?? "null")).Append('\n');
        if (done.Count < asked)
            sb.Append($"Stopped there: {asked - done.Count} later step(s) not run.\n");
        var text = sb.ToString();
        return text.Length > MaxText ? text[..MaxText] + "\n… (cut short)" : text;
    }
}
