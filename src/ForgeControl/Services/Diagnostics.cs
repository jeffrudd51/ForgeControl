using System.Text;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// What's working and what isn't, in plain words: each printer's link, the server or client link, the slicer profile sync,
/// the update feed and recent problems. Shown in ⚙ Settings → Diagnostics; "Copy diagnostics" adds versions and the
/// latest log lines. Never includes keys, tokens or the pairing code.
/// </summary>
public static class Diagnostics
{
    public sealed record Item(string Area, string Text, bool Ok);

    /// <summary>One line per area, for the Settings window. UI thread.</summary>
    public static List<Item> Summary(IEnumerable<PrinterViewModel> printers)
    {
        var s = App.Settings;
        var list = new List<Item>();
        foreach (var p in printers)
        {
            var mr = p.Moonraker;
            var since = mr.LinkSince.ToString("MMM d h:mm tt");
            list.Add(mr.Link switch
            {
                LinkState.Online => new Item(p.Name, $"Connected to {p.Host} since {since}. {p.StatusText}.", true),
                LinkState.KlipperNotReady => new Item(p.Name, $"{p.Host} answers, but Klipper isn't ready ({mr.KlippyState}).", false),
                LinkState.Connecting when mr.LastError.Length == 0 => new Item(p.Name, $"Connecting to {p.Host}…", false),
                _ => new Item(p.Name, $"Can't reach {p.Host}" + (mr.LastError.Length > 0 ? $": {mr.LastError}" : "") +
                                      ". Check that it's on and on the same network.", false),
            });
        }

        if (s.IsHub)
        {
            var hub = App.Hub;
            list.Add(hub?.Error is { } err
                ? new Item("Server", $"Not running: {err}", false)
                : new Item("Server", $"Running on {string.Join(", ", hub?.Addresses ?? new())}.", hub != null));
            foreach (var c in s.Clients)
            {
                var ago = DateTime.Now - c.LastSeen;
                list.Add(new Item($"  {c.Name}", $"Paired, ForgeControl {(c.Version.Length > 0 ? c.Version : "?")}, last seen {Ago(c.LastSeen)}.",
                                  ago < TimeSpan.FromDays(7)));
            }
            if (s.Clients.Count == 0) list.Add(new Item("  Paired PCs", "None yet: ⚙ Settings → Server and clients → Pair Device.", true));
            list.Add(new Item("Slicer presets", ProfileHub.ScanError.Length > 0 ? $"Master copy not updated: {ProfileHub.ScanError}"
                                                : $"Master copy of {ProfileHub.Count} presets" +
                                                  (ProfileHub.LastChange is { } lc ? $", last change {lc:MMM d h:mm tt}." : "."),
                              ProfileHub.ScanError.Length == 0));
        }
        else if (s.IsClient)
        {
            list.Add(App.LastServerError.Length > 0
                ? new Item("Server", $"Can't reach {s.HubName} at {s.HubAddress}: {App.LastServerError}", false)
                : new Item("Server", $"{s.HubName} at {s.HubAddress}" + (App.LastServerContact is { } t ? $", answered {Ago(t)}." : "."), true));
            list.Add(new Item("Slicer presets", ProfileClient.StatusText.Length > 0 ? ProfileClient.StatusText : "Not checked yet.",
                              !ProfileClient.StatusText.StartsWith("Slicer presets not synced")));
        }
        else list.Add(new Item("This PC", "ForgeControl on its own (not a server or client).", true));

        if (!s.IsClient)
            list.Add(!UpdateFeed.Enabled ? new Item("Updates", "Checking for updates is off.", true)
                   : UpdateFeed.LastError is { } ue ? new Item("Updates", $"Can't check GitHub for updates: {ue}", false)
                   : new Item("Updates", UpdateFeed.LastCheck is { } lc2 ? $"Checked {Ago(lc2)}: " +
                                (App.UpdateVersion is { } v ? $"{v} is available." : "up to date.") : "Not checked yet.", true));

        list.Add(new Item("Log", Log.Problems == 0 ? "No problems since ForgeControl started."
                                 : $"{Log.Problems} problem{(Log.Problems == 1 ? "" : "s")} since ForgeControl started (see the log).", Log.Problems == 0));
        return list;
    }

    /// <summary>The full report for "Copy diagnostics": versions, the summary, settings that matter, the latest log lines.</summary>
    public static string Report(IEnumerable<PrinterViewModel> printers)
    {
        var s = App.Settings;
        var sb = new StringBuilder();
        sb.AppendLine($"ForgeControl {Installer.Version} · {s.ProductName} · {Environment.MachineName}");
        sb.AppendLine($"Windows {Environment.OSVersion.Version} · .NET {Environment.Version} · {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"Installed: {(Installer.IsInstalled ? Installer.InstalledVersion ?? "yes" : "no")}{(AppSettings.Profile is { } prof ? $" · test profile {prof}" : "")}");
        sb.AppendLine();
        foreach (var i in Summary(printers)) sb.AppendLine($"{(i.Ok ? "OK " : "!! ")} {i.Area}: {i.Text}");
        sb.AppendLine();
        sb.AppendLine($"Printers: {string.Join("; ", s.Printers.Select(p => $"{p.Name} = {p.Host}:{p.MoonrakerPort}"))}");
        sb.AppendLine($"Library: {s.ProjectsFolder ?? "(none)"}");
        sb.AppendLine($"Slicer: {(SlicerProfiles.Exe ?? "not set up")} · presets in {Slicers.DataDir}");
        sb.AppendLine($"Updates: {(s.IsClient ? "from the server" : UpdateFeed.Enabled ? "from GitHub (" + UpdateFeed.Repo + ")" : "off")}");
        sb.AppendLine();
        sb.AppendLine("Latest log lines:");
        foreach (var l in Log.Recent(60)) sb.AppendLine("  " + l);
        return sb.ToString();
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalSeconds < 60 ? "just now" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} min ago"
             : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago" : $"{t:MMM d}";
    }
}
