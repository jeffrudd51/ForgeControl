using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// The filament preset for each spool loaded in each printer, for the Slicer tab's filament sync: our slicer reads
/// this file (FORGE_FILAMENTS) when it syncs filaments from a printer and selects these presets, your own included,
/// instead of a generic one. The picks are ForgeControl's own (<see cref="FilamentPicks.PresetFor"/>), the same as the
/// Print window and Claude's slicing use. Rewritten every few seconds while the slicer runs, only when it changes.
/// </summary>
public static class SlicerFilaments
{
    public static string FilePath => Path.Combine(AppSettings.LocalFolder, "slicer-filaments.json");

    static string? _last;

    /// <summary>
    /// {"printers":[{"host":"100.68.0.26","name":"Work U1","slots":["Sunlu PETG", null, …],"colors":["#FF6A2B", null, …]}]}.
    /// The slicer gives each filament slot its spool's preset and colour by itself when these change.
    /// </summary>
    public static string Json(IEnumerable<(string Host, string Name, IReadOnlyList<string?> Slots)> printers,
                              IReadOnlyList<IReadOnlyList<string?>>? colors = null) =>
        new JsonObject
        {
            ["printers"] = new JsonArray(printers.Select((p, i) =>
            {
                var o = new JsonObject
                {
                    ["host"] = p.Host,
                    ["name"] = p.Name,
                    ["slots"] = List(p.Slots),
                };
                if (colors != null && i < colors.Count) o["colors"] = List(colors[i]);
                return (JsonNode?)o;
            }).ToArray()),
        }.ToJsonString();

    static JsonArray List(IEnumerable<string?> items) =>
        new(items.Select(s => (JsonNode?)(s == null ? null : JsonValue.Create(s))).ToArray());

    /// <summary>"#RRGGBB" of a spool's colour, or null.</summary>
    public static string? Hex(System.Windows.Media.Brush? b) =>
        b is System.Windows.Media.SolidColorBrush s ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : null;

    /// <summary>Writes the current picks (on the UI thread: it reads the printers). Never throws.</summary>
    public static void Update(IEnumerable<PrinterViewModel> printers)
    {
        try
        {
            var list = printers.ToList();
            var loaded = list.Select(p => Enumerable.Range(0, p.Tools.Count > 0 ? p.Tools.Count : 4)
                .Select(h => FilamentCheck.LoadedFor(p, h) is { Empty: false } l ? l : null).ToList()).ToList();
            var json = Json(list.Select((p, i) => (p.Host, p.Name, (IReadOnlyList<string?>)loaded[i].Select(l => l == null ? null : FilamentPicks.PresetFor(l)).ToList())),
                            loaded.Select(ls => (IReadOnlyList<string?>)ls.Select(l => Hex(l?.Color)).ToList()).ToList());
            if (json == _last && File.Exists(FilePath)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, FilePath, true);
            _last = json;
        }
        catch (Exception e) { Log.Warn("Slicer: couldn't write the filament picks", e); }
    }
}
