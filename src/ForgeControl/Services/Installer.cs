using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl installs itself: run as "ForgeControl-Setup.exe" it copies itself to
/// %LOCALAPPDATA%\Programs\ForgeControl (no admin needed), adds the Start menu entry and an entry in
/// Settings → Apps (uninstall runs "ForgeControl.exe --uninstall"). Any other file name runs the app directly.
/// </summary>
public static class Installer
{
    static string Suffix => AppSettings.Profile is { } p ? "-" + p : "";

    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ForgeControl" + Suffix);

    public static string InstalledExe => Path.Combine(InstallDir, "ForgeControl.exe");

    static string UninstallKey => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ForgeControl" + Suffix;

    /// <summary>This build's version, its alpha/beta tag included ("0.1.0-alpha.1"): the project's &lt;Version&gt;.</summary>
    public static string Version { get; } =
        (System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(Installer).Assembly)
            ?.InformationalVersion ?? typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "").Split('+')[0];

    /// <summary>This exe was started as the setup file.</summary>
    public static bool IsSetup =>
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").Contains("setup", StringComparison.OrdinalIgnoreCase)
        || Environment.GetEnvironmentVariable("FORGECONTROL_TEST_SETUP") is { Length: > 0 };   // testing: preview the setup screens

    public static bool IsInstalled => File.Exists(InstalledExe);

    /// <summary>This copy may own the Start menu entry and start-with-Windows: it is the installed one, or nothing is installed.</summary>
    public static bool OwnsShell => !IsInstalled || string.Equals(Environment.ProcessPath, InstalledExe, StringComparison.OrdinalIgnoreCase);

    public static string? InstalledVersion
    {
        get
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
                return k?.GetValue("DisplayVersion") as string;
            }
            catch { return null; }
        }
    }

    /// <summary>There are settings from an earlier copy (offer to start fresh).</summary>
    public static bool HasOldSettings => File.Exists(AppSettings.FilePath);

    /// <summary>Asks a running ForgeControl to quit and waits for it (true when none is left).
    /// Timeout.InfiniteTimeSpan waits for as long as it takes (e.g. while the slicer asks about unsaved work).</summary>
    public static bool CloseRunningCopy(TimeSpan wait)
    {
        try { EventWaitHandle.OpenExisting(App.ExitEventName).Set(); } catch { /* none running */ }
        var me = Environment.ProcessId;
        var until = wait == Timeout.InfiniteTimeSpan ? DateTime.MaxValue : DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            if (!Running().Any(p => p.Id != me)) return true;
            Thread.Sleep(250);
        }
        return !Running().Any(p => p.Id != me);
    }

    /// <summary>
    /// A ForgeControl setup is running (the install/update window, or a quiet --update): an update that waits for the
    /// slicer's unsaved work looks for it to see that the installer is still there.
    /// </summary>
    public static bool SetupRunning()
    {
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName.StartsWith("ForgeControl-Setup", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { /* a system process with no readable name: not ours */ }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return false;
    }

    static IEnumerable<Process> Running()
    {
        foreach (var p in Process.GetProcessesByName("ForgeControl").Concat(Process.GetProcessesByName("ForgeControl-Setup")))
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            if (path == null || p.Id == Environment.ProcessId) continue;
            // A test profile only closes its own installed copy, never the real app.
            if (AppSettings.Profile != null && !string.Equals(path, InstalledExe, StringComparison.OrdinalIgnoreCase)) continue;
            yield return p;
        }
    }

    /// <summary>Moves this PC's ForgeControl settings and data aside (nothing is deleted). Returns where to.</summary>
    public static string StartFresh()
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
        string? moved = null;
        foreach (var dir in new[] { AppSettings.Folder, AppSettings.LocalFolder })
        {
            if (!Directory.Exists(dir)) continue;
            var to = $"{dir}.old-{stamp}";
            Directory.Move(dir, to);
            moved ??= to;
        }
        try { StartupRegistration.Set(false); } catch { }
        return moved ?? "";
    }

    /// <summary>Copies this exe into place, adds the Start menu entry and the Settings → Apps entry.</summary>
    /// <returns>False when the program is in place but its slicer couldn't be unpacked and none is there: ForgeControl
    /// tries again itself when it starts.</returns>
    public static bool Install()
    {
        var slicerOk = true;
        var src = Environment.ProcessPath!;
        Directory.CreateDirectory(InstallDir);
        // ForgeControl is closed by now, so a slicer still running from here was left behind by it.
        SlicerPayload.CloseSlicers(SlicerPayload.FolderFor(InstallDir));
        var tmp = InstalledExe + ".new";
        File.Copy(src, tmp, overwrite: true);
        File.Move(tmp, InstalledExe, overwrite: true);

        // ForgeControl Slicer, carried at the end of the setup file. If it can't be unpacked, the slicer that's there stays.
        try { SlicerPayload.Install(src, InstallDir); }
        catch (Exception e)
        {
            Log.Warn("Couldn't unpack ForgeControl Slicer", e);
            slicerOk = File.Exists(Path.Combine(SlicerPayload.FolderFor(InstallDir), "orca-slicer.exe"));
        }

        AppIdentity.EnsureShortcut(InstalledExe);

        using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
        k.SetValue("DisplayName", "ForgeControl" + (AppSettings.Profile is { } p ? $" ({p})" : ""));
        k.SetValue("DisplayVersion", Version);
        k.SetValue("Publisher", "ForgeControl");
        k.SetValue("DisplayIcon", InstalledExe);
        k.SetValue("InstallLocation", InstallDir);
        k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        k.SetValue("EstimatedSize", (int)(FolderSize(InstallDir) / 1024), RegistryValueKind.DWord);
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);

        // A new icon shows on the taskbar pin and in the Start menu straight away, not after the next sign-in.
        try { AppIdentity.RefreshIcons(InstalledExe); } catch (Exception e) { Log.Warn("Couldn't refresh the shortcuts' icons", e); }
        return slicerOk;
    }

    static long FolderSize(string dir)
    {
        try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch { return new FileInfo(InstalledExe).Length; }
    }

    /// <summary>
    /// The settings files in <see cref="AppSettings.Folder"/>: printers, paired devices, notifications. Everything else in
    /// it and in <see cref="AppSettings.LocalFolder"/> is the user's work (slicer presets, spools, calibrations, chats).
    /// </summary>
    public static void RemoveSettingsFiles(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in Directory.EnumerateFiles(folder, "settings*.json*").ToList())
            try { File.Delete(f); } catch (Exception e) { Log.Warn($"Couldn't remove {Path.GetFileName(f)}", e); }
    }

    /// <summary>The PowerShell line that deletes the program folder once this process has ended.</summary>
    public static string RemoveFolderCommand(int pid, string folder) =>
        $"Wait-Process -Id {pid} -Timeout 120 -ErrorAction SilentlyContinue; Start-Sleep 1; " +
        $"Remove-Item -LiteralPath '{folder.Replace("'", "''").Replace("\u2019", "\u2019\u2019")}' -Recurse -Force";

    /// <summary>
    /// Removes the app: Start menu entry, start with Windows, the Settings → Apps entry, and (optionally) its settings,
    /// or with <paramref name="removeWork"/> everything it kept on this PC.
    /// The program folder is deleted a moment after this process exits. Gallery projects are never touched.
    /// </summary>
    public static void Uninstall(bool removeSettings, bool removeWork)
    {
        try { if (File.Exists(AppIdentity.ShortcutPath)) File.Delete(AppIdentity.ShortcutPath); } catch { }
        try { StartupRegistration.Set(false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\AppUserModelId\{AppIdentity.Aumid}", throwOnMissingSubKey: false); } catch { }
        if (removeSettings) RemoveSettingsFiles(AppSettings.Folder);
        if (removeWork)
        {
            foreach (var dir in new[] { AppSettings.Folder, AppSettings.LocalFolder })
                try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
        }
        // This exe is in the folder being removed: let cmd delete it once we've exited.
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{RemoveFolderCommand(Environment.ProcessId, InstallDir)}\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
        catch { }
    }
}
