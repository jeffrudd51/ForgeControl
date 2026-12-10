using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// "Always allow" in the Claude panel. Claude Code suggests saving the exact command, which never comes up again
/// word for word, so it kept asking. This widens a command rule to its first word ("Get-Content *"). The ask rules
/// in ClaudeWorkspace.WritePermissions still win, so "irm *" never lets a POST to a printer through.
/// </summary>
public static class ClaudeRules
{
    /// <summary>Commands that change or remove things: their rules stay exact.</summary>
    static readonly HashSet<string> KeepExact = new(StringComparer.OrdinalIgnoreCase)
    {
        "Remove-Item", "rm", "del", "erase", "rd", "rmdir", "ri", "Move-Item", "mv", "move", "Copy-Item", "cp", "copy",
        "Rename-Item", "ren", "Set-Content", "Add-Content", "Out-File", "New-Item", "ni", "Clear-Content", "Set-Item",
        "Stop-Process", "kill", "Start-Process", "start", "saps", "Invoke-Expression", "iex", "powershell", "pwsh",
        "cmd", "bash", "sh", "git", "Restart-Computer", "Stop-Computer", "Set-ExecutionPolicy", "Set-ItemProperty",
        "reg", "schtasks", "sc", "net", "netsh",
    };

    /// <summary>One shell command rule widened to its first word, or the same rule when that isn't safe.</summary>
    public static string BroadenCommand(string command)
    {
        var c = command.Trim();
        if (c.Length == 0 || c.EndsWith('*') || c.Contains('\n')) return command;
        var m = Regex.Match(c, @"^[A-Za-z][\w.-]*");
        if (!m.Success) return command;               // "$x = …", "& 'C:\…'", "(…)": keep as it is
        var word = m.Value;
        if (KeepExact.Contains(word) || KeepExact.Contains(Path.GetFileNameWithoutExtension(word))) return command;
        return c.Length == word.Length ? command : word + " *";
    }

    /// <summary>The permission suggestions with exact shell commands widened; null stays null.</summary>
    public static JsonArray? Broaden(JsonArray? suggestions)
    {
        if (suggestions == null) return null;
        var copy = (JsonArray)suggestions.DeepClone();
        foreach (var s in copy.OfType<JsonObject>())
        {
            if (s["rules"] is not JsonArray rules) continue;
            var seen = new HashSet<string>();
            for (var i = rules.Count - 1; i >= 0; i--)
            {
                if (rules[i] is not JsonObject r) continue;
                if (r["toolName"]?.ToString() is "Bash" or "PowerShell" && r["ruleContent"]?.ToString() is { } content)
                    r["ruleContent"] = BroadenCommand(content);
                if (!seen.Add($"{r["toolName"]}|{r["ruleContent"]}")) rules.RemoveAt(i);
            }
        }
        return copy;
    }
}
