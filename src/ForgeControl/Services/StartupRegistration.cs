using Microsoft.Win32;

namespace ForgeControl.Services;

/// <summary>"Start with Windows" via the current user's Run key. Starts hidden in the tray.</summary>
public static class StartupRegistration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string ValueName => "ForgeControl" + (AppSettings.Profile is { } p ? "-" + p : "");

    static string Command => $"\"{Environment.ProcessPath}\" --tray";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>If enabled, make sure it points at this copy of the exe (it may have been moved or updated).</summary>
    public static void Refresh()
    {
        try
        {
            // Carry "Start with Windows" over from the app's old name.
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
                if (key?.GetValue("U1 Command Center") is string)
                {
                    key.DeleteValue("U1 Command Center", throwOnMissingValue: false);
                    Set(true);
                }
            if (IsEnabled && Installer.OwnsShell) Set(true);
        }
        catch (Exception e) { Log.Warn("Couldn't update start with Windows", e); }
    }
}
