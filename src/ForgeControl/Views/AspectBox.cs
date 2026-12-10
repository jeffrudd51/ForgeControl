using System.Windows;
using System.Windows.Controls;

namespace ForgeControl.Views;

/// <summary>
/// Keeps its child at a fixed aspect ratio (16:9 by default), as large as fits, centred.
/// With unlimited height (inside a scrolling list) it takes width × ratio; with limited height it shrinks to fit.
/// </summary>
public sealed class AspectBox : Decorator
{
    public static readonly DependencyProperty RatioProperty = DependencyProperty.Register(
        nameof(Ratio), typeof(double), typeof(AspectBox),
        new FrameworkPropertyMetadata(16.0 / 9.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Ratio
    {
        get => (double)GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    Size Fit(Size available)
    {
        var w = double.IsInfinity(available.Width) ? 640 : available.Width;
        var h = w / Ratio;
        if (!double.IsInfinity(available.Height) && h > available.Height)
        {
            h = available.Height;
            w = h * Ratio;
        }
        return new Size(Math.Max(0, w), Math.Max(0, h));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size = Fit(constraint);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = Fit(arrangeSize);
        var x = (arrangeSize.Width - size.Width) / 2;
        var y = 0.0; // top-aligned so cameras line up across cards
        Child?.Arrange(new Rect(new Point(x, y), size));
        return arrangeSize;
    }
}
