using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>One job from a printer's history, reduced to what the stats need.</summary>
public sealed record StatJob(string Printer, string File, StatOutcome Outcome, DateTime Started, double PrintSeconds, double Grams);

public enum StatOutcome { Finished, Cancelled, Failed, Printing }

/// <summary>One Gallery project's prints in the range.</summary>
public sealed record StatProject(string Name, int Prints, double Hours, DateTime Last, double Cost = 0);

/// <summary>Collects print history from every printer (Moonraker) and the Gallery (project.json) for the Stats view.</summary>
public static class PrintStats
{
    /// <summary>Every job on this printer since <paramref name="since"/> (null = all), newest first. Pages 200 at a time, at most 5000.</summary>
    public static async Task<List<StatJob>> JobsAsync(PrinterViewModel p, DateTime? since)
    {
        var jobs = new List<StatJob>();
        for (var start = 0; start < 5000; start += 200)
        {
            var args = new JsonObject { ["limit"] = 200, ["start"] = start, ["order"] = "desc" };
            if (since is { } s) args["since"] = new DateTimeOffset(s).ToUnixTimeSeconds();
            var r = await p.Moonraker.CallAsync("server.history.list", args, timeoutSeconds: 30);
            var page = (r?["jobs"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new();
            foreach (var j in page) jobs.Add(ToJob(p.Name, j));
            if (page.Count < 200) break;
        }
        return jobs;
    }

    static StatJob ToJob(string printer, JsonObject j)
    {
        var status = J.Str(j["status"]) ?? "";
        var outcome = status switch
        {
            "completed" => StatOutcome.Finished,
            "cancelled" => StatOutcome.Cancelled,
            "in_progress" => StatOutcome.Printing,
            _ => StatOutcome.Failed,   // error, klippy_shutdown, klippy_disconnect, interrupted
        };
        var meta = j["metadata"] as JsonObject;
        var weight = J.Num(meta?["filament_weight_total"]) ?? 0;
        var totalMm = J.Num(meta?["filament_total"]) ?? 0;
        var usedMm = J.Num(j["filament_used"]) ?? 0;
        // The slicer's weight is for the whole print: scale it by how much was actually extruded (a cancelled print used less).
        var grams = weight <= 0 ? 0
                  : totalMm > 0 ? weight * Math.Clamp(usedMm / totalMm, 0, 1)
                  : outcome == StatOutcome.Finished ? weight : 0;
        return new StatJob(printer, J.Str(j["filename"]) ?? "", outcome,
            DateTimeOffset.FromUnixTimeMilliseconds((long)((J.Num(j["start_time"]) ?? 0) * 1000)).LocalDateTime,
            J.Num(j["print_duration"]) ?? 0, grams);
    }

    /// <summary>The Gallery projects printed since <paramref name="since"/>, most printed first.</summary>
    public static async Task<List<StatProject>> ProjectsAsync(DateTime? since)
    {
        List<ProjectInfo> projects;
        if (App.Settings.IsClient) projects = (await HubClient.ProjectsAsync()).Select(h => h.Project).ToList();
        else if (App.Settings.ProjectsFolder is { Length: > 0 } root && System.IO.Directory.Exists(root))
            projects = await Task.Run(() => ProjectStore.List(root));
        else projects = new();

        return projects
            .Select(p => (p, h: p.History.Where(e => since == null || e.Date >= since).ToList()))
            .Where(x => x.h.Count > 0)
            .Select(x => new StatProject(x.p.Name.Length > 0 ? x.p.Name : x.p.FolderName, x.h.Count,
                                         x.h.Sum(e => e.PrintSeconds) / 3600, x.h.Max(e => e.Date),
                                         x.h.Sum(e => Costing.Of(e, e.Plate >= 0 && e.Plate < x.p.Plates.Count ? x.p.Plates[e.Plate] : null))))
            .OrderByDescending(s => s.Prints).ThenByDescending(s => s.Hours)
            .ToList();
    }
}
