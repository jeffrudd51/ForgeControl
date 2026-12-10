using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ForgeControl.Views;

static class WindowHelper
{
    /// <summary>
    /// When a pop-up window closes, Windows hands focus to "the next window in line", which can be some other
    /// app, so ForgeControl drops behind it. Handing focus back to the owner first keeps ForgeControl in front.
    /// </summary>
    public static void KeepOwnerInFront(Window w)
    {
        w.Closing += (_, e) =>
        {
            if (!e.Cancel && w.Owner is { IsVisible: true } owner && w.IsActive) owner.Activate();
        };
    }

    /// <summary>Lets old WinForms dialogs (the color picker) belong to a WPF window.</summary>
    public sealed class Win32Owner(Window w) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = new WindowInteropHelper(w).Handle;
    }

    // ---- disabled buttons look disabled -----------------------------------------------------

    static readonly DependencyProperty HookedProperty =
        DependencyProperty.RegisterAttached("Hooked", typeof(bool), typeof(WindowHelper), new PropertyMetadata(false));

    /// <summary>
    /// The Fluent theme dims a disabled button's plain text, but not an icon + text built from a panel (Cool down,
    /// Print, Delete…), which then looks clickable. This dims those too, for every button in the app.
    /// </summary>
    public static void DimDisabledIconButtons()
    {
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Primitives.ButtonBase), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is not System.Windows.Controls.Primitives.ButtonBase b || (bool)b.GetValue(HookedProperty)) return;
                b.SetValue(HookedProperty, true);
                void Apply() { if (b.Content is UIElement inner) inner.Opacity = b.IsEnabled ? 1 : 0.4; }   // plain text is dimmed by the theme
                b.IsEnabledChanged += (_, _) => Apply();
                Apply();
            }));
    }

    // ---- every window stays on its screen ---------------------------------------------------

    /// <summary>Keeps every ForgeControl window inside the screen it opens on (called once at start).</summary>
    public static void KeepWindowsOnScreen()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is not Window w || w is MainWindow || w is AlertPopup) return;   // those place themselves
            Fit(w);
            // Windows that size to their content can grow later (a printer picked, rows added): fit again then.
            if (w.SizeToContent != SizeToContent.Manual) w.SizeChanged += (_, _) => Fit(w);
        }));
    }

    static bool _fitting;

    /// <summary>
    /// No taller or wider than the screen's work area (above the taskbar), and moved fully onto it. Content that
    /// still doesn't fit gets a scroll bar, so buttons at the bottom are never out of reach.
    /// </summary>
    static void Fit(Window w)
    {
        if (_fitting || w.WindowState != WindowState.Normal || PresentationSource.FromVisual(w) is not { CompositionTarget: { } target }) return;
        _fitting = true;
        try
        {
            var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(w).Handle).WorkingArea;
            var toDip = target.TransformFromDevice;
            var tl = toDip.Transform(new Point(screen.Left, screen.Top));
            var br = toDip.Transform(new Point(screen.Right, screen.Bottom));
            var area = new Rect(tl, br);

            if (w.ActualHeight > area.Height + 1)
            {
                if (w.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight)
                {
                    w.MaxHeight = area.Height;
                    if (w.Content is UIElement c and not ScrollViewer && !HasScroller(c))
                    {
                        w.Content = null;
                        w.Content = new ScrollViewer { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                                                       HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                    }
                }
                else w.Height = area.Height;
            }
            if (w.ActualWidth > area.Width + 1) w.Width = area.Width;

            var height = Math.Min(w.ActualHeight, area.Height);
            var width = Math.Min(w.ActualWidth, area.Width);
            if (w.Top + height > area.Bottom) w.Top = area.Bottom - height;
            if (w.Top < area.Top) w.Top = area.Top;
            if (w.Left + width > area.Right) w.Left = area.Right - width;
            if (w.Left < area.Left) w.Left = area.Left;
        }
        catch { /* placement is a nicety: never let it break a window */ }
        finally { _fitting = false; }
    }

    /// <summary>Does the window's own layout already scroll (a ScrollViewer around most of it)?</summary>
    static bool HasScroller(UIElement root) =>
        root is Panel p && p.Children.OfType<ScrollViewer>().Any() || root is Decorator { Child: ScrollViewer };
}
