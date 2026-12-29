using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ForgeControl.Views;

/// <summary>A plain child window in the WPF tree for the slicer's window to sit in; keeps that window filling it.</summary>
public class SlicerHost : HwndHost
{
    public IntPtr Container { get; private set; }

    /// <summary>The slicer's window, once it has put itself in the container.</summary>
    public IntPtr Child => Container == IntPtr.Zero ? IntPtr.Zero : GetWindow(Container, 5 /* GW_CHILD */);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_EX_LAYERED = 0x80000;
        // Layered and fully opaque: the slicer then gets a solid surface of its own. Otherwise Windows blends it onto
        // this window's see-through backdrop (Mica), and everything the slicer draws with plain Windows controls (they
        // leave their pixels "transparent") comes out lighter than its custom-drawn parts: a patchy, washed-out sidebar.
        Container = CreateWindowEx(WS_EX_LAYERED, "static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN, 0, 0, 100, 100,
                                   hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        SetLayeredWindowAttributes(Container, 0, 255, 2 /* LWA_ALPHA */);
        return new HandleRef(this, Container);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
        Container = IntPtr.Zero;
    }

    Rect _placed = Rect.Empty;

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        // WPF calls this on every layout pass of the window (e.g. each printer status update), and the base moves the
        // container even when nothing changed: that makes the slicer erase and redraw its whole window, a visible flash.
        _calls++;
        if (rcBoundingBox == _placed) { LogRate(); return; }
        _placed = rcBoundingBox;
        base.OnWindowPositionChanged(rcBoundingBox);
        FitChild();
    }

    /// <summary>
    /// Moves the hidden window to its place in the layout as it is now. WPF only moves it once it shows, so it came up
    /// at its old size first and covered what had been opened beside it.
    /// </summary>
    public void PlaceWhileHidden()
    {
        if (IsVisible || Container == IntPtr.Zero || ActualWidth <= 0 || ActualHeight <= 0) return;
        if (PresentationSource.FromVisual(this) is not { CompositionTarget: { } target, RootVisual: { } root }) return;
        var at = TransformToAncestor(root).TransformBounds(new Rect(RenderSize));
        at.Transform(target.TransformToDevice);
        SetWindowPos(Container, IntPtr.Zero, (int)Math.Round(at.X), (int)Math.Round(at.Y), (int)Math.Round(at.Width), (int)Math.Round(at.Height),
                     0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
        FitChild();
    }

    int _calls, _resizes;
    DateTime _since = DateTime.Now;

    public void FitChild()
    {
        var child = Child;
        if (child == IntPtr.Zero || !GetClientRect(Container, out var r)) return;
        // Only when the size really changed: every resize makes the slicer lay out and redraw its whole window,
        // and WPF calls this on many layout passes that don't move anything.
        if (GetWindowRect(child, out var cur) && cur.Right - cur.Left == r.Right - r.Left && cur.Bottom - cur.Top == r.Bottom - r.Top)
        {
            LogRate();
            return;
        }
        _resizes++;
        // From another thread, and ASYNCWINDOWPOS: a slicer busy loading a model takes the size when it can. From this
        // thread Windows waits for it even with that flag (the two windows share their input), and ForgeControl froze.
        var (w, h) = (r.Right - r.Left, r.Bottom - r.Top);
        Task.Run(() => SetWindowPos(child, IntPtr.Zero, 0, 0, w, h, 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */ | 0x4000 /* ASYNCWINDOWPOS */));
        LogRate();
    }

    // Prototype diagnostics: how often WPF asks, and how often the slicer really gets resized.
    void LogRate()
    {
        if ((DateTime.Now - _since).TotalSeconds < 30) return;
        Services.Log.Info($"Slicer tab: {_calls} position updates, {_resizes} real resizes in the last {(DateTime.Now - _since).TotalSeconds:0} s");
        _calls = _resizes = 0;
        _since = DateTime.Now;
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);

    /// <summary>
    /// A question window of the slicer's on screen (a dialog with a title bar, outside the tab), or zero. Its menus,
    /// tooltips and drop-down lists have no title bar, so they don't count.
    /// </summary>
    public static IntPtr DialogOf(int pid)
    {
        var found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            const long WS_CAPTION = 0x00C00000;
            if ((GetWindowLongPtr(h, -16 /* GWL_STYLE */).ToInt64() & WS_CAPTION) != WS_CAPTION) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>A window's title (the slicer's starts with '*' while its project has unsaved changes).</summary>
    public static string WindowTitle(IntPtr h)
    {
        if (h == IntPtr.Zero) return "";
        var n = GetWindowTextLength(h);
        if (n <= 0) return "";
        var s = new System.Text.StringBuilder(n + 2);
        GetWindowText(h, s, s.Capacity);
        return s.ToString();
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int max);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

    /// <summary>Hands the slicer a file to open (WM_COPYDATA, the way a second copy of the slicer passes it on).</summary>
    public static bool SendOpen(IntPtr slicer, string message)
    {
        if (slicer == IntPtr.Zero) return false;
        var text = Marshal.StringToHGlobalUni(message);
        try
        {
            var data = new COPYDATASTRUCT { dwData = 1, cbData = (message.Length + 1) * 2, lpData = text };
            // Not forever if the slicer is busy: it only queues the file and answers at once.
            return SendMessageTimeout(slicer, 0x004A /* WM_COPYDATA */, IntPtr.Zero, ref data, 0x0002 /* ABORTIFHUNG */, 5000, out _) != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    /// <summary>Hands the slicer a ForgeControl request ("calib\n…"): WM_COPYDATA marked "FORG". It answers at once.</summary>
    public static bool SendForge(IntPtr slicer, string message)
    {
        if (slicer == IntPtr.Zero) return false;
        var text = Marshal.StringToHGlobalUni(message);
        try
        {
            var data = new COPYDATASTRUCT { dwData = ForgeMessage, cbData = (message.Length + 1) * 2, lpData = text };
            return SendMessageTimeout(slicer, 0x004A /* WM_COPYDATA */, IntPtr.Zero, ref data, 0x0002 /* ABORTIFHUNG */, 5000, out _) != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    /// <summary>Text the slicer sends the tab (its Print and Save), on the UI thread.</summary>
    public event Action<string>? Message;

    const int ForgeMessage = 0x464F5247;   // "FORG", set by our slicer build (forge_notify)

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x004A /* WM_COPYDATA */ && lParam != IntPtr.Zero)
        {
            var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
            if (data.dwData == ForgeMessage && data.lpData != IntPtr.Zero && data.cbData >= 2)
            {
                var text = Marshal.PtrToStringUni(data.lpData, data.cbData / 2).TrimEnd('\0');
                // Answer at once: the slicer waits for it. The work happens after.
                Dispatcher.BeginInvoke(() => Message?.Invoke(text));
                handled = true;
                return 1;
            }
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    [StructLayout(LayoutKind.Sequential)] struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
}
