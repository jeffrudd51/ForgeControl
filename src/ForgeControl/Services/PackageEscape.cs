using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl isn't a packaged app, but a program started by one (the Claude desktop app, for one) inherits that
/// app's package, and Windows closes everything in a package whenever the app updates. Found 2026-12-04: the server
/// was closed twice that way, logged as "Windows is shutting down". So when ForgeControl finds itself inside a
/// package it starts again through a one-time scheduled task (which runs outside it) and the first copy quits.
/// </summary>
public static class PackageEscape
{
    public const string RelaunchedArg = "--relaunched";
    const int NoPackage = 15700;   // APPMODEL_ERROR_NO_PACKAGE

    [DllImport("kernel32.dll")]
    static extern int GetCurrentPackageFullName(ref uint length, char[]? name);

    /// <summary>True when this process runs inside some app's package.</summary>
    public static bool InsidePackage()
    {
        try
        {
            uint len = 0;
            return GetCurrentPackageFullName(ref len, null) != NoPackage;
        }
        catch { return false; }   // the call isn't there (very old Windows): no packages either
    }

    static string TaskName(string? profile) => "ForgeControl start" + (profile is { } p ? " " + p : "");

    /// <summary>
    /// The scheduled task's command line: the same program and arguments, plus <see cref="RelaunchedArg"/> so it never
    /// loops. A test copy (FORGECONTROL_PROFILE) goes through cmd so its profile carries over.
    /// </summary>
    public static string CommandLine(string exe, IEnumerable<string> args, string? profile)
    {
        var all = args.Where(a => a != RelaunchedArg).Append(RelaunchedArg).Select(a => a.Contains(' ') ? $"\"{a}\"" : a);
        var run = $"\"{exe}\" {string.Join(" ", all)}";
        return profile == null ? run : $"cmd.exe /c set FORGECONTROL_PROFILE={profile}&& {run}";
    }

    /// <summary>Starts ForgeControl again outside the package. False if that couldn't be set up (then stay as we are).</summary>
    public static bool Relaunch(string[] args, string? profile, string? exe = null)
    {
        exe ??= Environment.ProcessPath;
        if (exe == null) return false;
        var name = TaskName(profile);
        // /sc once needs a time; it never comes to that: /run starts it now and the new copy deletes the task.
        if (Schtasks("/create", "/tn", name, "/tr", CommandLine(exe, args, profile), "/sc", "once", "/st", "23:59", "/it", "/rl", "LIMITED", "/f") != 0)
            return false;
        if (Schtasks("/run", "/tn", name) == 0) return true;
        Schtasks("/delete", "/tn", name, "/f");
        return false;
    }

    /// <summary>The relaunched copy removes the one-time task.</summary>
    public static void Cleanup(string? profile)
    {
        try { Schtasks("/delete", "/tn", TaskName(profile), "/f"); } catch { }
    }

    static int Schtasks(params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return -1; }
        return p.ExitCode;
    }
}
