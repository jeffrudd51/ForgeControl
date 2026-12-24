using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ForgeControl.Views;

/// <summary>
/// A bar of controls with a group of buttons beside them: when the window is too narrow for both, the group moves to a
/// row of its own, so nothing is cut off or squeezed out.
/// </summary>
public static class BarFit
{
    /// <param name="bar">A DockPanel holding the group.</param>
    /// <param name="group">The buttons (a WrapPanel, so they wrap when even their own row is too narrow).</param>
    /// <param name="leave">How much width the rest of the bar needs beside them.</param>
    /// <param name="stacked">Where the group goes when it doesn't fit (Top or Bottom); beside the rest it's on the right.</param>
    public static void Attach(DockPanel bar, Panel group, double leave, Dock stacked = Dock.Bottom)
    {
        var queued = false;
        void Fit()
        {
            queued = false;
            if (bar.ActualWidth <= 0) return;
            var want = Width(group) + leave > bar.ActualWidth;
            DockPanel.SetDock(group, want ? stacked : Dock.Right);
            group.Margin = !want ? default : stacked == Dock.Bottom ? new Thickness(-8, 8, 0, 0) : new Thickness(-8, 0, 0, 8);
        }
        void Soon()
        {
            if (queued) return;
            queued = true;
            bar.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Fit);
        }
        bar.SizeChanged += (_, e) => { if (e.WidthChanged) Soon(); };
        group.SizeChanged += (_, _) => Soon();
    }

    /// <summary>The width these controls need in one row.</summary>
    public static double Width(Panel group)
    {
        double sum = 0;
        foreach (UIElement c in group.Children)
        {
            if (c.Visibility == Visibility.Collapsed) continue;
            if (!c.IsMeasureValid || c.DesiredSize.Width <= 0) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            sum += c.DesiredSize.Width;
        }
        return sum;
    }
}
