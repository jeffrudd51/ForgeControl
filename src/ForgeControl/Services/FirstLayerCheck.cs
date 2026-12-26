using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

public enum LayerVerdict { Good, Problem, Unclear }

/// <summary>
/// When a print's first layer is done, a few camera pictures are taken. The clearest use is the journal; with the switch
/// in Settings → Notifications on, Claude also looks at them and an alert says so when something is plainly wrong. It
/// never touches the print. The cameras look across the plate at a low angle, so "couldn't tell" is a normal answer and
/// only shows in the journal.
/// </summary>
public static class FirstLayerCheck
{
    public const string Prompt = """
        You check the first layer of a 3D print from camera pictures taken as the first layer finished, a few seconds apart. The built-in camera sits low at the front of the printer and looks across the plate at a shallow angle; the print head often hides part of it. The plate is dark, textured and speckled: speckle, glare and its printed markings are normal, and so is a thin purge line along the left edge and a small square purge tower.
        Answer with one line of JSON only: {"verdict":"good|problem|unclear","why":"at most 15 plain words"}
        problem: only when you can plainly see loose strands or blobs on the plate, a corner or edge lifted off it, plastic dragged around or stuck to the nozzle, or an obvious gap where plastic should be. Say where.
        good: you can see the printed layer and it lies flat and whole as far as it shows.
        unclear: no printed layer in view, or it is hidden, blurred or too dark to judge. Never guess: a false alarm is worse than unclear.
        """;

    public static (LayerVerdict Verdict, string Why) Read(string answer)
    {
        var m = Regex.Match(answer, @"\{.*?\}", RegexOptions.Singleline);
        if (m.Success)
            try
            {
                var o = JsonNode.Parse(m.Value) as JsonObject;
                var why = o?["why"]?.ToString().Trim() ?? "";
                if (why.Length > 200) why = why[..200];
                return o?["verdict"]?.ToString() switch
                {
                    "good" => (LayerVerdict.Good, why),
                    "problem" when why.Length > 0 => (LayerVerdict.Problem, why),
                    _ => (LayerVerdict.Unclear, why),
                };
            }
            catch { }
        return (LayerVerdict.Unclear, "");
    }

    public static string Say(LayerVerdict v, string why) =>
        (v switch { LayerVerdict.Good => "Looked good", LayerVerdict.Problem => "Something looked wrong", _ => "Couldn't tell from the camera" })
        + (why.Length > 0 ? $": {why}" : ".");

    /// <summary>Runs on the UI thread, beside the print.</summary>
    public static async Task RunAsync(PrinterViewModel p, string file, NotificationSettings settings, PrintJournal journal)
    {
        try
        {
            var pictures = new List<byte[]>();
            for (var i = 0; i < 3; i++)
            {
                if (i > 0) await Task.Delay(4000);   // the head has moved: it hides something else
                foreach (var (_, bytes) in await p.CameraPicturesAsync()) pictures.Add(bytes);
            }
            if (pictures.Count == 0) return;
            var keep = pictures[pictures.Count / 2];
            journal.NoteFirstLayer(p.Name, file, null, keep);
            if (!settings.CheckFirstLayer) return;
            var answer = await Task.Run(() => ClaudeLook.AskAsync(Prompt, "Check this first layer.", pictures.Take(6).ToList()));
            var (verdict, why) = Read(answer);
            Log.Info($"First layer check on {p.Name}: {verdict} ({why})");
            journal.NoteFirstLayer(p.Name, file, Say(verdict, why), keep);
            if (verdict != LayerVerdict.Problem || p.PrintState is not ("printing" or "paused")) return;
            p.RaiseAlert(AlertKind.FirstLayerProblem, $"{p.JobTitle}: look at the first layer", $"{p.Name}: {why.TrimEnd('.')}. The print carries on; it's up to you.");
        }
        catch (Exception e) { Log.Warn($"First layer check on {p.Name} didn't work", e); }
    }
}
