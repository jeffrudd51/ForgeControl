using System.Windows;
using System.Windows.Controls;

namespace ForgeControl.Views;

/// <summary>Tiles in even columns that fill the width: as many as fit at <see cref="Min"/> wide, every row as tall as its tallest.</summary>
public sealed class TilePanel : Panel
{
    public double Min { get; set; } = 240;
    public double Gap { get; set; } = 16;

    internal static (int Columns, double Width) Fit(double available, double min, double gap)
    {
        if (double.IsInfinity(available) || available <= min) return (1, double.IsInfinity(available) ? min : available);
        var n = Math.Max(1, (int)((available + gap) / (min + gap)));
        return (n, (available - gap * (n - 1)) / n);
    }

    protected override Size MeasureOverride(Size available)
    {
        var (n, w) = Fit(available.Width, Min, Gap);
        double total = 0, row = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Measure(new Size(w, double.PositiveInfinity));
            row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
            if (i % n == n - 1 || i == InternalChildren.Count - 1) { total += row + (total > 0 ? Gap : 0); row = 0; }
        }
        return new Size(double.IsInfinity(available.Width) ? w : available.Width, total);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (n, w) = Fit(final.Width, Min, Gap);
        double y = 0;
        for (var i = 0; i < InternalChildren.Count; i += n)
        {
            var end = Math.Min(i + n, InternalChildren.Count);
            var h = Enumerable.Range(i, end - i).Max(k => InternalChildren[k].DesiredSize.Height);
            for (var k = i; k < end; k++) InternalChildren[k].Arrange(new Rect((k - i) * (w + Gap), y, w, h));
            y += h + Gap;
        }
        return final;
    }
}
