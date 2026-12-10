using System.Diagnostics;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

public enum ClaudeState { Checking, NotInstalled, SignedOut, SignedIn, Error }

public sealed record ClaudeStatus(ClaudeState State, string? Account = null, string? Plan = null, string? Error = null);

/// <summary>
/// Is Claude Code installed and signed in on this PC? Install it (Anthropic's official installer) and sign in
/// (claude auth login), each in a visible window so the person sees what happens.
/// </summary>
public static class ClaudeSetup
{
    public static async Task<ClaudeStatus> CheckAsync()
    {
        var exe = ClaudeSession.FindClaude();
        if (exe == null) return new(ClaudeState.NotInstalled);
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            };
            foreach (var a in new[] { "auth", "status", "--json" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await p.WaitForExitAsync(cts.Token);
            var j = JsonNode.Parse(await output);
            var signedIn = j?["loggedIn"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
            if (!signedIn) return new(ClaudeState.SignedOut);
            var plan = j?["subscriptionType"]?.ToString() ?? j?["planTier"]?.ToString();
            var account = j?["email"]?.ToString();
            if (j?["authMethod"]?.ToString() is { } m && m != "claude.ai") plan ??= m;
            return new(ClaudeState.SignedIn, account, plan);
        }
        catch (Exception e) { return new(ClaudeState.Error, Error: e.Message); }
    }

    /// <summary>Opens a window that runs "claude auth login" (it opens the browser); returns when that window closes.</summary>
    public static async Task SignInAsync()
    {
        var exe = ClaudeSession.FindClaude() ?? throw new InvalidOperationException("Claude Code isn't installed yet.");
        var psi = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = true,
            Arguments = $"/c title Sign in to Claude && \"{exe}\" auth login && echo. && echo Signed in. This window closes in a moment. && timeout /t 4 >nul || pause",
        };
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync();
    }

    /// <summary>Runs Anthropic's official Windows installer in a visible PowerShell window; returns when it closes.</summary>
    public static async Task InstallAsync()
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = true,
            Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"$host.UI.RawUI.WindowTitle = 'Installing Claude Code'; " +
                        "Write-Host 'Installing Claude Code with the official installer from claude.ai...'; " +
                        "irm https://claude.ai/install.ps1 | iex; Write-Host ''; Read-Host 'Done. Press Enter to close'\"",
        };
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync();
    }
}
