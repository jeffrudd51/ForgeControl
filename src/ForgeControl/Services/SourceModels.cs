using System.IO;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// Finds the source .3mf for a print, so the Gallery keeps it for re-slicing later: a .3mf next to the exported
/// file, or one from the slicer's recent-projects list (ours / Orca / Snapmaker Orca), matched by name.
/// </summary>
public static class SourceModels
{
    static IEnumerable<string> SlicerConfigs()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        // Our slicer first; other Orca-family slicers someone may also use. The slicer isn't read.
        foreach (var d in new[] { Slicers.DataDir }.Concat(new[] { "OrcaSlicer", "Snapmaker_Orca", "BambuStudio" }.Select(x => Path.Combine(roaming, x))))
        {
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.EnumerateFiles(d, "*.conf")) yield return f;
        }
    }

    /// <summary>The slicers' recently opened .3mf projects, newest first, that still exist.</summary>
    public static List<string> RecentProjects()
    {
        var list = new List<string>();
        foreach (var conf in SlicerConfigs())
        {
            try
            {
                var text = File.ReadAllText(conf);
                var block = Regex.Match(text, "\"recent_projects\"\\s*:\\s*\\{(.*?)\\}", RegexOptions.Singleline);
                if (!block.Success) continue;
                foreach (Match m in Regex.Matches(block.Groups[1].Value, "\"\\d+\"\\s*:\\s*\"(.*?)\""))
                {
                    var path = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (path.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && !list.Contains(path)) list.Add(path);
                }
            }
            catch { }
        }
        return list;
    }

    /// <summary>The slicer's last export folder (a good place to start a file picker).</summary>
    public static string? LastExportFolder()
    {
        foreach (var conf in SlicerConfigs())
        {
            try
            {
                var m = Regex.Match(File.ReadAllText(conf), "\"last_export_path\"\\s*:\\s*\"(.*?)\"");
                var p = m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : null;
                if (p != null && Directory.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    static string Key(string s)
    {
        s = Path.GetFileName(s);
        foreach (var suffix in new[] { ".gcode.3mf", ".3mf", ".gcode" })
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { s = s[..^suffix.Length]; break; }
        s = Regex.Replace(s, @"_plate_\d+$", "", RegexOptions.IgnoreCase);
        return Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", "");
    }

    /// <summary>The best-matching source .3mf for an exported file or job name, or null.</summary>
    public static string? Find(string exportedFileOrName)
    {
        var key = Key(exportedFileOrName);
        if (key.Length < 4) return null;

        // Same folder as the export: "spool_winder.3mf" next to "spool_winder_plate_2.gcode.3mf".
        var dir = Path.GetDirectoryName(exportedFileOrName);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            var near = Directory.EnumerateFiles(dir, "*.3mf")
                .Where(f => !f.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(f => key.StartsWith(Key(f)) && Key(f).Length >= 4);
            if (near != null) return near;
        }

        // The slicer's recent projects: the job name usually starts with the project's name
        // ("Not so XL Female Nutcracker snapmaker-orca PLA 296.3g 8h51m" → "Not so XL Female Nutcracker_snapmaker-orca.3mf").
        return RecentProjects().FirstOrDefault(f => Key(f).Length >= 4 && (key.StartsWith(Key(f)) || Key(f).StartsWith(key)));
    }
}
