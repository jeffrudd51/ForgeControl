using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using Microsoft.Win32;

namespace ForgeControl.Services;

/// <summary>
/// Gives the app a proper Windows identity (AppUserModelID) so its notifications pop up:
/// the process uses the ID, and a Start menu shortcut carries the same ID (Windows looks there for the
/// app's name and icon). Also makes "ForgeControl" searchable from Start.
/// </summary>
public static class AppIdentity
{
    public const string Aumid = "ForgeControl.Desktop";
    const string DisplayName = "ForgeControl";

    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        DisplayName + (AppSettings.Profile is { } p ? $" ({p})" : "") + ".lnk");

    public static void Register()
    {
        SetCurrentProcessExplicitAppUserModelID(Aumid);
        try { RemoveOldName(); } catch { /* nothing old to remove */ }
        try { WriteRegistry(); } catch (Exception e) { Log.Warn("Couldn't register for Windows notifications", e); }
        // Once installed, the Start menu entry belongs to the installed copy, not a loose exe that was run.
        if (Installer.OwnsShell) try { EnsureShortcut(Environment.ProcessPath!); } catch (Exception e) { Log.Warn("Couldn't create the Start menu shortcut (Windows needs it to show notifications)", e); }
    }

    /// <summary>The app used to be called "U1 Command Center": drop its Start menu entry and Windows registration.</summary>
    static void RemoveOldName()
    {
        var oldLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "U1 Command Center.lnk");
        if (File.Exists(oldLink)) File.Delete(oldLink);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\AppUserModelId\U1CommandCenter.Desktop", throwOnMissingSubKey: false);
    }

    static void WriteRegistry()
    {
        var icon = Path.Combine(AppSettings.LocalFolder, "app.png");
        Directory.CreateDirectory(AppSettings.LocalFolder);
        // Rewritten whenever the icon changes, so notifications show the current logo
        using (var src = Application.GetResourceStream(new Uri("pack://application:,,,/ForgeControl;component/Assets/app.png"))!.Stream)
        using (var ms = new MemoryStream())
        {
            src.CopyTo(ms);
            var bytes = ms.ToArray();
            if (!File.Exists(icon) || !File.ReadAllBytes(icon).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(icon, bytes);
        }
        using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{Aumid}");
        key.SetValue("DisplayName", DisplayName);
        key.SetValue("IconUri", icon);
    }

    /// <summary>Creates or repairs the Start menu shortcut so it points at this exe and carries the app ID.</summary>
    public static void EnsureShortcut(string exe)
    {
        var link = (IShellLinkW)new CShellLink();

        if (File.Exists(ShortcutPath))
        {
            ((IPersistFile)link).Load(ShortcutPath, 0);
            var sb = new System.Text.StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            if (string.Equals(sb.ToString(), exe, StringComparison.OrdinalIgnoreCase) && ReadAumid(link) == Aumid) return;
            link = (IShellLinkW)new CShellLink();
        }

        link.SetPath(exe);
        link.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
        link.SetIconLocation(exe, 0);
        link.SetDescription("Both Snapmaker U1 printers: status, cameras and notifications");

        var store = (IPropertyStore)link;
        var key = AppUserModelIdKey;
        var pv = PropVariant.FromString(Aumid);
        try
        {
            store.SetValue(ref key, ref pv);
            store.Commit();
        }
        finally { pv.Clear(); }

        Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath)!);
        ((IPersistFile)link).Save(ShortcutPath, true);
    }

    /// <summary>
    /// After an update: Windows keeps showing the old icon for a pinned or Start menu shortcut until it re-reads it.
    /// Re-saves ForgeControl's own shortcuts (Start menu, and a taskbar pin if there is one) and tells Explorer that
    /// icons changed, so a new icon shows straight away. Other shortcuts are left alone.
    /// </summary>
    public static void RefreshIcons(string exe)
    {
        var pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        var links = new List<string> { ShortcutPath };
        if (Directory.Exists(pins)) links.AddRange(Directory.EnumerateFiles(pins, "*.lnk"));
        foreach (var path in links.Where(File.Exists))
        {
            try
            {
                var link = (IShellLinkW)new CShellLink();
                ((IPersistFile)link).Load(path, 0);
                var sb = new System.Text.StringBuilder(1024);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                // Pins of Windows' own items (File Explorer, Control Panel) have no file path: not ours, skip quietly.
                if (sb.Length == 0 || !string.Equals(Path.GetFullPath(sb.ToString()), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) continue;
                link.SetIconLocation(exe, 0);
                ((IPersistFile)link).Save(path, true);
            }
            catch (Exception e) { Log.Warn($"Couldn't refresh the icon of {Path.GetFileName(path)}", e); }
        }
        SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    static string? ReadAumid(IShellLinkW link)
    {
        var key = AppUserModelIdKey;
        ((IPropertyStore)link).GetValue(ref key, out var pv);
        try { return pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : null; }
        finally { pv.Clear(); }
    }

    static PropertyKey AppUserModelIdKey => new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    // ---- COM interop -------------------------------------------------------------------

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class CShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int cch, IntPtr findData, uint flags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int cch, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct PropertyKey(Guid fmtid, uint pid)
    {
        public Guid fmtid = fmtid;
        public uint pid = pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant
    {
        public ushort vt;
        ushort r1, r2, r3;
        public IntPtr p;
        IntPtr p2;

        public static PropVariant FromString(string s) => new() { vt = 31 /* VT_LPWSTR */, p = Marshal.StringToCoTaskMemUni(s) };

        public void Clear()
        {
            PropVariantClear(ref this);
        }

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PropVariant pvar);
    }
}
