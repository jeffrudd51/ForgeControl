using System.IO;
using System.Text.Json;

namespace ForgeControl.Services;

public sealed class PrinterConfig
{
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public int MoonrakerPort { get; set; } = 7125;
    public int WebPort { get; set; } = 80;

    /// <summary>"u1" (Snapmaker U1, the default) or "kobra" (Anycubic Kobra on Rinkhals).</summary>
    public string Kind { get; set; } = PrinterKind.U1;

    /// <summary>Show the USB camera plugged into this printer instead of its own (when one answers).</summary>
    public bool UsbCamera { get; set; }
    /// <summary>With a USB camera: the other camera shows as a small picture in a corner. Kept on this PC.</summary>
    public bool SmallPicture { get; set; }
    /// <summary>Its corner: 0 top left, 1 top right, 2 bottom left, 3 bottom right.</summary>
    public int SmallCorner { get; set; } = 2;

    /// <summary>Synced folder your phone uploads this printer's failure photos to (optional).</summary>
    public string? PhotoFolder { get; set; }

    /// <summary>A Shelly smart plug that follows this printer's chamber light: its IP address or host name (optional).</summary>
    public string? PlugHost { get; set; }
}

/// <summary>The warnings ForgeControl itself shows (not the printers' alerts): which ones, and where.</summary>
public sealed class WarningSettings
{
    public bool Offline { get; set; } = true;
    public bool ToSave { get; set; } = true;
    public bool LowSpool { get; set; } = true;
    public bool Care { get; set; } = true;
    public bool Backup { get; set; } = true;
    public bool Disk { get; set; } = true;
    /// <summary>Alerts at the top of the window: the word, its number, its list and the slim bar. Off: none of them.</summary>
    public bool Show { get; set; } = true;
    /// <summary>A slim bar under the tabs instead of the number on Alerts.</summary>
    public bool Bar { get; set; }

    public void AllOff() => Offline = ToSave = LowSpool = Care = Backup = Disk = false;
}

public sealed class NotificationSettings
{
    public bool Finished { get; set; } = true;
    public bool Failed { get; set; } = true;
    public bool Cancelled { get; set; } = true;
    public bool Paused { get; set; } = true;
    public bool Problems { get; set; } = true;
    public bool Offline { get; set; } = true;
    public bool FirstLayer { get; set; }
    /// <summary>Claude looks at the first layer's camera pictures and an alert says when something is plainly wrong. Off until
    /// turned on: the pictures go to Claude.</summary>
    public bool CheckFirstLayer { get; set; }
    public bool Snapshots { get; set; } = true;

    public void AllOff() => Finished = Failed = Cancelled = Paused = Problems = Offline = FirstLayer = CheckFirstLayer = false;

    /// <summary>Phone alerts through ntfy (sent by the server or a single PC only; off until turned on).</summary>
    public bool Phone { get; set; }
    /// <summary>The ntfy server: ntfy.sh unless you run your own.</summary>
    public string PhoneServer { get; set; } = "https://ntfy.sh";
    /// <summary>A long random topic, made when phone alerts are first turned on. Anyone who knows it can read the alerts.</summary>
    public string? PhoneTopic { get; set; }
    /// <summary>Attach a camera snapshot to phone alerts (it's uploaded to the ntfy server). Off by default.</summary>
    public bool PhoneSnapshots { get; set; }

    /// <summary>During quiet hours notifications go silently to the notification center without popping up.</summary>
    public bool QuietHours { get; set; }
    public string QuietStart { get; set; } = "22:00";
    public string QuietEnd { get; set; } = "07:00";

    public bool InQuietHours(DateTime now)
    {
        if (!QuietHours
            || !TimeOnly.TryParse(QuietStart, out var start)
            || !TimeOnly.TryParse(QuietEnd, out var end)
            || start == end) return false;
        var t = TimeOnly.FromDateTime(now);
        return start < end ? t >= start && t < end : t >= start || t < end;
    }
}

/// <summary>A PC paired with this hub. Only a hash of its key is kept.</summary>
public sealed class PairedClient
{
    public string Name { get; set; } = "";
    public string KeyHash { get; set; } = "";
    public DateTime Paired { get; set; }
    public DateTime LastSeen { get; set; }
    /// <summary>The ForgeControl version it last connected with.</summary>
    public string Version { get; set; } = "";
}

/// <summary>Where the main window was (in WPF units) and whether it was maximized.</summary>
public sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool Maximized);

/// <summary>Per-PC settings in %APPDATA%\ForgeControl\settings.json.</summary>
public sealed class AppSettings
{
    public List<PrinterConfig> Printers { get; set; } = new();
    public NotificationSettings Notifications { get; set; } = new();

    /// <summary>The Gallery: numbered project folders go here (on the hub, or this PC when standalone).</summary>
    public string? ProjectsFolder { get; set; }

    /// <summary>Where Library backups (one zip each) go. Null = Documents\ForgeControl\Backups.</summary>
    public string? BackupFolder { get; set; }

    /// <summary>Automatic Library backups: "off", "day" or "week".</summary>
    public string BackupEvery { get; set; } = "day";
    /// <summary>When a backup last succeeded (automatic or by hand).</summary>
    public DateTime? BackupLastAt { get; set; }
    /// <summary>When a backup last ran, successful or not.</summary>
    public DateTime? BackupLastTried { get; set; }
    /// <summary>True when the last backup succeeded.</summary>
    public bool BackupLastOk { get; set; }
    /// <summary>What the last backup said, for Settings and the "needs attention" bar.</summary>
    public string BackupLastResult { get; set; } = "";
    /// <summary>The Queue tab as a list instead of the timeline.</summary>
    public bool QueueAsList { get; set; }

    /// <summary>"dark", "light", or "system" to follow Windows.</summary>
    public string Look { get; set; } = "system";

    /// <summary>Which warnings show, and how. See <see cref="WarningSettings"/>.</summary>
    public WarningSettings Warnings { get; set; } = new();

    /// <summary>Items closed on the "needs attention" bar, and when (see <see cref="AttentionDismissals"/>).</summary>
    public Dictionary<string, DateTime> AttentionClosed { get; set; } = new();

    /// <summary>After a successful print, empty that printer's photo folder (to the Recycle Bin).</summary>
    public bool TrashPhotosAfterSuccess { get; set; } = true;

    /// <summary>Cameras use the printers' smooth H.264 stream over WebRTC (MJPEG while it connects or if it can't).</summary>
    public bool CameraWebRtc { get; set; } = true;

    /// <summary>Filament price per kg for spools without a price of their own (Spools tab).</summary>
    public double FilamentPricePerKg { get; set; } = 20;

    /// <summary>The price of a kilowatt-hour, for the electricity in Stats; 0 while it isn't set.</summary>
    public double PowerPricePerKwh { get; set; }

    /// <summary>For each ACE that dried for over a day: when that run began, so it's only said once (see DryerWatch).</summary>
    public Dictionary<string, DateTime> LongDrying { get; set; } = new();

    /// <summary>The folder last imported with Import → A folder… (the picker starts there).</summary>
    public string? LastImportFolder { get; set; }

    /// <summary>The process each Make window was last sliced with, by make ("Lithophane", "Box"), so it opens on it.</summary>
    public Dictionary<string, string> ProcessPicks { get; set; } = new();
    /// <summary>Fine-detail picks per project folder ("head|tool,tool"): ticked filaments and the small head.</summary>
    public Dictionary<string, string> FineDetailPicks { get; set; } = new();

    /// <summary>The Gallery's plates were checked once for toolheads that don't match their gcode (0.9.31).</summary>
    public bool PlateToolsChecked { get; set; }

    /// <summary>The main window's last size, position and maximized state, restored at start.</summary>
    public WindowPlacement? MainWindow { get; set; }

    /// <summary>How wide the printer cards are (0: as wide as the row gives). A card's grip drags it.</summary>
    public double PrinterCardWidth { get; set; }

    /// <summary>The last firmware link pasted for a printer update (offered again next time).</summary>
    public string? FirmwareLink { get; set; }

    /// <summary>The window's close button hides to the tray instead of quitting.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>The setup guide was finished: it doesn't come back, even with no printer added yet.</summary>
    public bool SetupDone { get; set; }
    public bool TrayTipShown { get; set; }

    // ---- Claude ---------------------------------------------------------------------------
    /// <summary>The last Claude conversation, to continue after a restart.</summary>
    public string? ClaudeSessionId { get; set; }
    /// <summary>Claude's model: "opus", "sonnet" or "haiku" (Claude Code's aliases for the latest of each).</summary>
    public string ClaudeModel { get; set; } = "opus";
    /// <summary>How hard Claude thinks: low, medium, high, xhigh or max.</summary>
    public string ClaudeEffort { get; set; } = "high";
    /// <summary>True: ask before every command (the old way). False: Claude Code's auto mode, which asks only
    /// before risky actions; anything that acts on a printer or changes the Library always asks (ClaudeWorkspace).</summary>
    public bool ClaudeAskAll { get; set; }
    /// <summary>The Claude panel's Trust is on until turned off (across new chats and restarts), not for 3 hours.</summary>
    public bool ClaudeTrustAlways { get; set; }

    /// <summary>Where 3D models are made from pictures: "pc" (this PC's graphics card) or "server" (the NAS or a PC
    /// on the network).</summary>
    public string GeneratorOn { get; set; } = ForgeControl.Services.GeneratorServer.ThisPc;

    /// <summary>The generator server's address, for example http://my-nas:8090.</summary>
    public string GeneratorServer { get; set; } = ForgeControl.Services.GeneratorServer.DefaultAddress;

    /// <summary>The server's token, encrypted with Windows DPAPI for this user. Never plain text, never shown again.</summary>
    public string? GeneratorToken { get; set; }

    /// <summary>Offer new 3D models and zips in the Downloads folder for the Library (a bar at the top of the Library).</summary>
    public bool WatchDownloads { get; set; } = true;
    public bool ClaudeOpen { get; set; }
    public double ClaudeWidth { get; set; } = 460;

    /// <summary>How wide the calibration wizard pane is when it's open in the right column.</summary>
    public double WizardWidth { get; set; } = 520;

    /// <summary>Updates: null = GitHub's releases for this repo (the source since 0.1.0-alpha.28), "off" = never.</summary>
    public string? UpdateFeedUrl { get; set; }
    /// <summary>When GitHub was last read successfully for an update: it's read by itself once a day.</summary>
    public DateTime? UpdateCheckedAt { get; set; }
    /// <summary>The newer version that check found, so it's still offered after a restart.</summary>
    public string? UpdateFound { get; set; }

    /// <summary>Gallery order: number (1, 2, 3), newest, printed (recently printed), most, name.</summary>
    public string GallerySort { get; set; } = "number";
    /// <summary>The version whose What's new was shown (null: from before 0.9.48).</summary>
    public string? LastSeenVersion { get; set; }
    /// <summary>The Library collection shown (null: all projects).</summary>
    public string? LibraryCollection { get; set; }
    /// <summary>The sort was picked by hand (since 0.9.16). Before that "newest" was only the default, so it becomes "number".</summary>
    public bool GallerySortChosen { get; set; }

    /// <summary>Project folders with plates being printed from the Gallery, run by this PC.</summary>
    public List<string> ActiveRuns { get; set; } = new();
    /// <summary>Library prints that finished well and wait on their printer's card for Keep / Don't keep, oldest first.</summary>
    public List<KeepAsk> KeepAsks { get; set; } = new();
    /// <summary>Spools drying on printers' beds now, so a restart carries on.</summary>
    public List<BedDry> BedDries { get; set; } = new();
    /// <summary>U1 print options picked in the Print window, per printer name (Job 21).</summary>
    public Dictionary<string, PrintOptionPrefs> PrintOptions { get; set; } = new();

    /// <summary>Filament colors you've picked lately (#RRGGBB), newest first.</summary>
    public List<string> RecentColors { get; set; } = new();

    /// <summary>Last dryer run you started (°C, hours), offered again next time.</summary>
    public int DryTemp { get; set; } = 50;
    public int DryHours { get; set; } = 4;

    // ---- Server and clients --------------------------------------------------------------------
    // In code and settings the server is called the hub; the app shows it as "ForgeControl Server".
    /// <summary>standalone (ForgeControl, just this PC), hub (ForgeControl Server) or client (ForgeControl Client).</summary>
    public string Role { get; set; } = "standalone";
    public int HubPort { get; set; } = 7130;
    /// <summary>Hub: the PCs paired with it.</summary>
    public List<PairedClient> Clients { get; set; } = new();
    /// <summary>Client: the hub's address ("100.82.1.2:7130"), its name and this PC's key for it.</summary>
    public string? HubAddress { get; set; }
    public string? HubName { get; set; }
    public string? HubKey { get; set; }
    public string? HubVersion { get; set; }
    /// <summary>Hub: which PC gets the "finished" pop-up for prints started in the slicer or on the printer's screen
    /// (printer name → paired PC's name; missing = the server itself).</summary>
    public Dictionary<string, string> PopupPc { get; set; } = new();
    /// <summary>Hub: who started the print now on each printer (a paired PC's name, "" = the server). Kept across restarts.</summary>
    public Dictionary<string, string> JobOrigins { get; set; } = new();
    /// <summary>Printers renamed: old name → new name, so history recorded under an old name shows the new one.</summary>
    public Dictionary<string, string> PrinterRenames { get; set; } = new();
    /// <summary>Client: each printer's name (by address) as this PC and the server last agreed on it.</summary>
    public Dictionary<string, string> PrinterNamesAgreed { get; set; } = new();
    /// <summary>Calibration wizard: when each printer's toolheads were last aligned (on its own screen), by printer name.</summary>
    public Dictionary<string, DateTime> ToolheadsAligned { get; set; } = new();
    /// <summary>After "Make this PC the server" on another PC: where the server went (this PC tells clients for two weeks).</summary>
    public string? MovedTo { get; set; }
    public string? MovedToName { get; set; }
    public DateTime? MovedAt { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool IsHub => Role == "hub";
    [System.Text.Json.Serialization.JsonIgnore] public bool IsClient => Role == "client" && !string.IsNullOrEmpty(HubKey);

    /// <summary>What this copy is called in title bars: ForgeControl Server, ForgeControl Client or ForgeControl.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ProductName => Role switch { "hub" => "ForgeControl Server", "client" => "ForgeControl Client", _ => "ForgeControl" };

    /// <summary>
    /// A printer name from history, as it's called now: "U1 Home" (an earlier name with the same words) → "Home U1".
    /// Names that match no printer stay as they are. Only for showing; history keeps what was recorded.
    /// </summary>
    public string CurrentPrinterName(string recorded)
    {
        if (Printers.Any(p => p.Name == recorded)) return recorded;
        // Renamed since (perhaps more than once).
        for (var i = 0; i < 10 && PrinterRenames.TryGetValue(recorded, out var next); i++)
        {
            recorded = next;
            if (Printers.Any(p => p.Name == recorded)) return recorded;
        }
        static string Key(string n) => string.Join(' ', n.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Order());
        return Printers.FirstOrDefault(p => Key(p.Name) == Key(recorded))?.Name ?? recorded;
    }

    /// <summary>The main window's title and the tray's first line: "ForgeControl Server 0.9.18".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ProductTitle => $"{ProductName} {(AppVersion.TryParse(Installer.Version, out var v) ? v.Display : Installer.Version)}";

    /// <summary>
    /// A second, separate copy of the app for testing (set FORGECONTROL_PROFILE=name): its own settings,
    /// data and single-instance lock, so it can run next to the real one.
    /// </summary>
    public static string? Profile =>
        Environment.GetEnvironmentVariable("FORGECONTROL_PROFILE") is { Length: > 0 } p ? p : null;

    static string AppDir => Profile == null ? "ForgeControl" : $"ForgeControl-{Profile}";

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppDir);

    /// <summary>Machine-local scratch (camera snapshots for notifications, etc.).</summary>
    public static string LocalFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDir);

    public static string FilePath => Path.Combine(Folder, "settings.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>The previous settings, kept by every save: used if settings.json is ever damaged.</summary>
    static string BackupPath => Path.Combine(Folder, "settings.bak.json");

    /// <summary>
    /// Reads settings.json. If it's damaged (a crash or power cut during a save, before 0.9.24), it's kept aside as
    /// settings.damaged-&lt;time&gt;.json and the backup is used, so a bad file never silently resets this PC.
    /// </summary>
    public static AppSettings Load()
    {
        if (TryRead(FilePath, out var s, out var error)) return s!;
        if (File.Exists(FilePath))
        {
            var aside = Path.Combine(Folder, $"settings.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(FilePath, aside, true); }
            catch (Exception e) { Log.Warn($"Couldn't keep a copy of the damaged settings.json as {Path.GetFileName(aside)}", e); }
            Log.Error($"settings.json can't be read ({error}); kept as {Path.GetFileName(aside)}");
            if (TryRead(BackupPath, out var backup, out _))
            {
                Log.Warn("Settings restored from settings.bak.json");
                backup!.Save();
                return backup;
            }
            Log.Error("No usable settings backup either: starting with the setup guide");
        }
        else if (Recover() is { } recovered) return recovered;
        // First run: no printers yet; the setup window asks for them.
        return new AppSettings();
    }

    /// <summary>
    /// settings.json is missing but a save left its pieces: Windows shut down between moving the old file aside
    /// (settings.bak.json) and moving the new one in (settings.json.tmp). The new one is used if it's whole, else the old.
    /// </summary>
    static AppSettings? Recover()
    {
        foreach (var (path, what) in new[] { (FilePath + ".tmp", "settings.json.tmp (a save cut off by a shutdown)"), (BackupPath, "settings.bak.json") })
        {
            if (!TryRead(path, out var s, out _)) continue;
            Log.Warn($"settings.json was missing: restored from {what}");
            s!.Save();
            return s;
        }
        return null;
    }

    static bool TryRead(string path, out AppSettings? settings, out string error)
    {
        settings = null;
        error = "";
        try
        {
            if (!File.Exists(path)) { error = "missing"; return false; }
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
            if (s == null) { error = "empty"; return false; }
            s.Notifications ??= new();
            s.Printers ??= new();
            foreach (var p in s.Printers) p.Kind = PrinterKind.Normalize(p.Kind);
            s.Clients ??= new(); s.PopupPc ??= new(); s.JobOrigins ??= new(); s.PrinterRenames ??= new(); s.PrinterNamesAgreed ??= new(); s.ToolheadsAligned ??= new();
            s.PrintOptions ??= new();
            if (!s.GallerySortChosen && s.GallerySort is "newest" or "oldest") s.GallerySort = "number";
            settings = s;
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    /// <summary>True until there's at least one printer and a Projects folder.</summary>
    public bool NeedsSetup => Printers.Count == 0 || string.IsNullOrEmpty(ProjectsFolder);

    static readonly object SaveGate = new();
    static string _lastSaveError = "";

    /// <summary>
    /// Saves safely: writes settings.json.tmp, then swaps it in and keeps the previous file as settings.bak.json, so
    /// a crash mid-save can't leave a half-written settings.json.
    /// </summary>
    public void Save()
    {
        lock (SaveGate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, BackupPath, ignoreMetadataErrors: true);
                else File.Move(tmp, FilePath);
                _lastSaveError = "";
            }
            catch (Exception e)
            {
                if (e.Message != _lastSaveError) Log.Warn("Couldn't save settings", e);   // once per kind of failure
                _lastSaveError = e.Message;
            }
        }
    }

}
