using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The rules that always ask first, even in auto mode.</summary>
public class ClaudePermissionsTests
{
    [Fact]
    public void Printer_commands_deletes_and_the_Library_always_ask()
    {
        var lib = Path.Combine(Path.GetTempPath(), "fc-lib-test");
        var file = ClaudeWorkspace.WritePermissions(new AppSettings { ProjectsFolder = lib });
        var ask = JsonNode.Parse(File.ReadAllText(file))!["permissions"]!["ask"]!.AsArray().Select(a => a!.ToString()).ToList();
        Assert.Contains("PowerShell(*gcode/script*)", ask);
        Assert.Contains("PowerShell(*-Method Post*)", ask);
        Assert.Contains("PowerShell(*Remove-Item*)", ask);
        Assert.DoesNotContain(ask, a => a.Contains("forca"));   // the old slicer's MCP tools are gone
        Assert.Contains($"Edit(//{lib.TrimEnd('\\').Replace('\\', '/')}/**)", ask);
    }

    // The same file is written each time, so these stay in this class (run one after another).
    static JsonObject Perms(AppSettings s, bool trusted = false) =>
        JsonNode.Parse(File.ReadAllText(ClaudeWorkspace.WritePermissions(s, trusted)))!["permissions"]!.AsObject();

    [Fact]
    public void ForgeControls_tools_need_no_card_unless_asked_to_ask_for_everything()
    {
        var normal = Perms(new AppSettings());
        Assert.Contains("mcp__forgecontrol", normal["allow"]!.AsArray().Select(a => a!.ToString()));
        Assert.Contains("PowerShell(*gcode/script*)", normal["ask"]!.AsArray().Select(a => a!.ToString()));   // raw G-code still asks

        var askAll = Perms(new AppSettings { ClaudeAskAll = true });
        Assert.DoesNotContain("mcp__forgecontrol", askAll["allow"]!.AsArray().Select(a => a!.ToString()));
    }

    [Fact]
    public void Trust_leaves_nothing_that_asks()
    {
        var trusted = Perms(new AppSettings(), trusted: true);
        Assert.Null(trusted["ask"]);
    }
}
