using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>"Always allow" covers that kind of command, except commands that change or remove things.</summary>
public class ClaudeRulesTests
{
    [Theory]
    [InlineData("Get-Content -Raw 'C:\\x.json' | ConvertFrom-Json", "Get-Content *")]
    [InlineData("irm \"http://1.2.3.4:7125/printer/objects/query?print_stats\"", "irm *")]
    [InlineData("curl.exe -s http://x/y", "curl.exe *")]
    [InlineData("Remove-Item -LiteralPath 'C:\\a.txt'", "Remove-Item -LiteralPath 'C:\\a.txt'")]   // stays exact
    [InlineData("$P='http://x'; irm $P", "$P='http://x'; irm $P")]                                  // not a plain command
    [InlineData("Get-Date", "Get-Date")]                                                            // nothing to widen
    [InlineData("Get-ChildItem *", "Get-ChildItem *")]                                              // already a pattern
    [InlineData("git status", "git status")]
    public void Widens_safe_commands_only(string command, string rule) =>
        Assert.Equal(rule, ClaudeRules.BroadenCommand(command));

    [Fact]
    public void Suggestions_are_widened_and_deduplicated()
    {
        var s = JsonNode.Parse("""
            [{"type":"addRules","behavior":"allow","destination":"localSettings","rules":[
              {"toolName":"PowerShell","ruleContent":"Get-Content a.txt"},
              {"toolName":"PowerShell","ruleContent":"Get-Content b.txt"},
              {"toolName":"mcp__forca__forca_status"}]}]
            """)!.AsArray();
        var rules = ClaudeRules.Broaden(s)![0]!["rules"]!.AsArray();
        Assert.Equal(2, rules.Count);
        Assert.Contains(rules, r => r!["ruleContent"]?.ToString() == "Get-Content *");
        Assert.Equal("Get-Content a.txt", s[0]!["rules"]![0]!["ruleContent"]!.ToString());   // the original is left alone
    }
}
