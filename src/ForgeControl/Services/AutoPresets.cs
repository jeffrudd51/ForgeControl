using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>The filament maker's own numbers for a spool, as found on their site.</summary>
public sealed record MakerNumbers(int NozzleLow, int NozzleHigh, int Nozzle, int BedLow, int BedHigh, int Bed, string Source);

/// <summary>
/// A branded spool is loaded and you have no preset of your own for it (brand, material and features): ForgeControl
/// makes one, "Sunlu PLA Silk", built on Snapmaker's closest U1 preset, then fills in the maker's own temperatures
/// (looked up by Claude on their site, in the background). It starts uncalibrated: the calibration wizard takes it
/// from there. Made once per name, only on the server (or a PC on its own), so your PCs don't each make one.
/// </summary>
public static class AutoPresets
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string StateFile => Path.Combine(AppSettings.LocalFolder, "auto-presets.json");
    static readonly object Gate = new();
    static readonly HashSet<string> Looking = new();
    static DateTime _lastCheck;

    /// <summary>The preset's name for a spool: brand, material, then its features ("Sunlu PLA Silk"). Null without a brand.</summary>
    public static string? NameFor(FilamentPicks.Kind k) =>
        k.Brand.Length == 0 || k.Material.Length == 0 ? null
            : string.Join(" ", new[] { k.Brand, k.Material }.Concat(k.Features.Order(StringComparer.Ordinal)));

    /// <summary>
    /// True when none of your presets is this spool: its brand and material, with every feature the spool names (MultiACE
    /// names only one, so your "Flashforge HS PLA Aurora" is the "Flashforge PLA High Speed" spool).
    /// </summary>
    public static bool Needs(FilamentPicks.Kind want, IEnumerable<FilamentPicks.Kind> mine) =>
        want.Brand.Length > 0 && !mine.Any(m => m.Material == want.Material && m.Brand == want.Brand && ProjectConverter.Missing(want.Features, m.Features) == 0);

    /// <summary>
    /// The new preset: built on <paramref name="parent"/>, named, with the maker's temperatures when known (the nozzle
    /// at the maker's recommended one, the first layer 5 °C hotter within their range, and the bed on every plate type).
    /// </summary>
    public static JsonObject Build(string name, string parent, JsonObject flatParent, string brand, MakerNumbers? maker)
    {
        var o = new JsonObject
        {
            ["from"] = "User", ["inherits"] = parent, ["name"] = name, ["filament_settings_id"] = new JsonArray(JsonValue.Create(name)),
            ["version"] = flatParent["version"]?.DeepClone() ?? "2.4.0.20",
            ["filament_vendor"] = new JsonArray(JsonValue.Create(brand)),
        };
        if (flatParent["filament_extruder_variant"] is { } variants) o["filament_extruder_variant"] = variants.DeepClone();
        var notes = $"Made by ForgeControl for a {name} spool, built on {parent}. Not calibrated yet: run the calibration wizard.";
        if (maker != null)
        {
            ApplyMaker(o, maker);
            notes += $"\nMaker's numbers: nozzle {maker.NozzleLow}–{maker.NozzleHigh} °C, bed {maker.BedLow}–{maker.BedHigh} °C ({maker.Source}).";
        }
        o["filament_notes"] = new JsonArray(JsonValue.Create(notes));
        return o;
    }

    /// <summary>Puts the maker's temperatures into a preset of yours (every per-extruder entry).</summary>
    public static void ApplyMaker(JsonObject o, MakerNumbers m)
    {
        var count = Math.Max(1, (o["filament_extruder_variant"] as JsonArray)?.Count ?? 1);
        void Set(string key, int v, int n) => o[key] = new JsonArray(Enumerable.Range(0, n).Select(_ => (JsonNode?)JsonValue.Create(v.ToString(Inv))).ToArray());
        // Nozzle settings: one per nozzle type (standard, high flow); the bed: one for the filament.
        Set("nozzle_temperature_range_low", m.NozzleLow, count);
        Set("nozzle_temperature_range_high", m.NozzleHigh, count);
        Set("nozzle_temperature", m.Nozzle, count);
        Set("nozzle_temperature_initial_layer", Math.Min(m.NozzleHigh, m.Nozzle + 5), count);
        foreach (var plate in new[] { "textured_plate_temp", "hot_plate_temp", "eng_plate_temp", "cool_plate_temp" })
        {
            Set(plate, m.Bed, 1);
            Set(plate + "_initial_layer", Math.Min(m.BedHigh, m.Bed + 5), 1);
        }
    }

    /// <summary>
    /// The maker's numbers from Claude's answer: the last {...} in it, with nozzle and bed ranges. Null when it has
    /// none or they don't make sense (so a wrong answer never lands in a preset).
    /// </summary>
    public static MakerNumbers? Parse(string answer)
    {
        var m = Regex.Matches(answer, @"\{[^{}]*\}");
        if (m.Count == 0) return null;
        try
        {
            if (JsonNode.Parse(m[^1].Value) is not JsonObject j) return null;
            int I(string k) => j[k] is JsonValue v && double.TryParse(v.ToString(), NumberStyles.Float, Inv, out var d) ? (int)Math.Round(d) : 0;
            int nl = I("nozzle_min"), nh = I("nozzle_max"), bl = I("bed_min"), bh = I("bed_max");
            int n = I("nozzle"), b = I("bed");
            if (nl < 150 || nh > 350 || nl > nh || bl < 0 || bh > 130 || bl > bh) return null;
            if (n < nl || n > nh) n = (int)(Math.Round((nl + nh) / 10.0) * 5);
            if (b < bl || b > bh) b = (bl + bh) / 2;
            return new MakerNumbers(nl, nh, n, bl, bh, b, j["source"]?.ToString() ?? "maker's site");
        }
        catch { return null; }
    }

    // ---- watching the loaded spools ------------------------------------------------------------

    /// <summary>
    /// Looks at the spools loaded in every printer (on the UI thread, every few seconds) and makes the presets that are
    /// missing. Quick: the maker lookup runs in the background.
    /// </summary>
    public static void Check(IEnumerable<PrinterViewModel> printers)
    {
        if (App.Settings.IsClient || DateTime.UtcNow - _lastCheck < TimeSpan.FromSeconds(30)) return;
        _lastCheck = DateTime.UtcNow;
        try
        {
            List<FilamentPicks.Kind>? mine = null;
            foreach (var p in printers)
                for (var h = 0; h < Math.Max(p.Tools.Count, 0); h++)
                {
                    var loaded = FilamentCheck.LoadedFor(p, h);
                    if (loaded.Empty || loaded.Type.Length == 0) continue;
                    var want = FilamentPicks.Of(loaded);
                    if (NameFor(want) is not { } name || Made().ContainsKey(name)) continue;
                    mine ??= SlicerProfiles.UserNames("filament").Select(n => FilamentPicks.OfPreset(n, SlicerProfiles.FilamentType(n))).ToList();
                    if (!Needs(want, mine)) continue;
                    Make(name, want, p.Name, h);
                    mine = null;
                }
        }
        catch (Exception e) { Log.Warn("Auto presets: couldn't check the loaded spools", e); }
    }

    static void Make(string name, FilamentPicks.Kind want, string printer, int head)
    {
        var choices = SlicerProfiles.U1Filaments();
        var parent = FilamentPicks.Best(want with { Brand = "" }, choices.Select(n => (n, FilamentPicks.OfPreset(n, SlicerProfiles.FilamentType(n)))),
                                        new HashSet<string>());
        if (parent == null) { Remember(name, "", "no Snapmaker preset of that material"); return; }
        var dir = Path.Combine(SlicerProfiles.AppData, "user", "default", "filament");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name + ".json");
        if (File.Exists(file)) { Remember(name, parent, "already there"); return; }
        var flat = SlicerProfiles.Flatten("filament", parent);
        Write(file, Build(name, parent, flat, want.Brand, null));
        File.WriteAllText(Path.ChangeExtension(file, ".info"),
            $"sync_info = update\nuser_id = \nsetting_id = \nbase_id = {flat["setting_id"]?.ToString() ?? ""}\nupdated_time = 0\n");
        SlicerProfiles.Reload();
        FilamentPicks.Forget();
        Remember(name, parent, "made");
        Log.Info($"Auto presets: made \"{name}\" on {parent} for {printer} T{head}");
        App.Notify("New filament preset", $"{name} (on {printer} T{head}) had no preset: made one from {parent}. Calibrate it: Tools → Calibration wizard.");
        _ = LookUpAsync(name, file);
    }

    static void Write(string file, JsonObject o) =>
        File.WriteAllText(file, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
                          new UTF8Encoding(false));

    /// <summary>Asks Claude (on this PC, with web search) for the maker's numbers, and puts them in the preset.</summary>
    static async Task LookUpAsync(string name, string file)
    {
        lock (Gate) if (!Looking.Add(name)) return;
        try
        {
            if (ClaudeSession.FindClaude() is not { } exe) { Log.Info("Auto presets: Claude isn't installed here, so the maker's numbers aren't looked up"); return; }
            var prompt =
                $"Find the filament maker's own recommended print settings for \"{name}\" 3D printer filament (1.75 mm), from the maker's " +
                "website, product page, spool label or technical data sheet (not a forum guess). Reply with one line of JSON only, like " +
                "{\"nozzle_min\":190,\"nozzle_max\":230,\"nozzle\":210,\"bed_min\":50,\"bed_max\":65,\"bed\":60,\"source\":\"https://...\"} " +
                "where nozzle and bed are the maker's recommended single values (the middle of their range if they give none). " +
                "If you can't find the maker's numbers, reply {\"none\":true}.";
            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = ClaudeWorkspace.Folder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { "-p", prompt, "--output-format", "json", "--model", "sonnet", "--allowedTools", "WebSearch", "WebFetch" })
                psi.ArgumentList.Add(a);
            Directory.CreateDirectory(ClaudeWorkspace.Folder);
            using var proc = Process.Start(psi)!;
            var output = proc.StandardOutput.ReadToEndAsync();
            _ = proc.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { proc.Kill(true); } catch { } Log.Warn("Auto presets: the maker lookup took too long"); return; }
            var text = await output;
            var answer = (JsonNode.Parse(text) as JsonObject)?["result"]?.ToString() ?? text;
            if (Parse(answer) is not { } maker) { Log.Info($"Auto presets: no maker's numbers found for \"{name}\""); Remember(name, null, "maker's numbers not found"); return; }

            // The preset may have changed meanwhile (calibrated, synced): put the numbers into what's there now, unless
            // the wizard already set the temperature.
            var o = JsonNode.Parse(await File.ReadAllTextAsync(file)) as JsonObject ?? throw new InvalidDataException("unreadable");
            if (o["nozzle_temperature"] != null && (o["filament_notes"]?.ToString() ?? "").Contains("nozzle_temperature:"))
                maker = maker with { Nozzle = int.Parse((o["nozzle_temperature"] as JsonArray)?[0]?.ToString() ?? maker.Nozzle.ToString(Inv), Inv) };
            ApplyMaker(o, maker);
            var notes = (o["filament_notes"] as JsonArray)?.FirstOrDefault()?.ToString() ?? "";
            notes += $"\nMaker's numbers: nozzle {maker.NozzleLow}–{maker.NozzleHigh} °C, bed {maker.BedLow}–{maker.BedHigh} °C ({maker.Source}).";
            o["filament_notes"] = new JsonArray(JsonValue.Create(notes));
            Write(file, o);
            SlicerProfiles.Reload();
            Remember(name, null, $"maker's numbers from {maker.Source}");
            Log.Info($"Auto presets: \"{name}\" has the maker's numbers: nozzle {maker.Nozzle} ({maker.NozzleLow}-{maker.NozzleHigh}), bed {maker.Bed} ({maker.Source})");
        }
        catch (Exception e) { Log.Warn($"Auto presets: the maker lookup for \"{name}\" failed", e); }
        finally { lock (Gate) Looking.Remove(name); }
    }

    // ---- what was made (so each is made once, and one you delete isn't made again) -------------------

    static Dictionary<string, string> Made()
    {
        lock (Gate)
            try { return File.Exists(StateFile) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StateFile)) ?? new() : new(); }
            catch { return new(); }
    }

    static void Remember(string name, string? parent, string what)
    {
        lock (Gate)
        {
            var all = Made();
            all[name] = $"{DateTime.Now:yyyy-MM-dd HH:mm} {(parent != null ? parent + ": " : "")}{what}";
            Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
