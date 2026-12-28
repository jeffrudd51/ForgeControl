using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Views;

/// <summary>
/// The model being printed, filling in from the bed up as the print goes: what is printed shows, the rest is a ghost,
/// with a glowing line where the nozzle is. Without a job (<see cref="Progress"/> below 0) it is just the picture.
/// </summary>
public sealed class BuildPicture : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(BuildPicture),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((BuildPicture)d)._span = null));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(BuildPicture),
        new FrameworkPropertyMetadata(-1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }

    (double Top, double Bottom)? _span;

    /// <summary>Where the model starts and ends in the picture, 0 to 1 from the top (slicer pictures have clear margins).</summary>
    internal static (double Top, double Bottom) Span(ImageSource? source)
    {
        if (source is not BitmapSource b || b.PixelWidth < 2 || b.PixelHeight < 2) return (0, 1);
        try
        {
            var f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            var (w, h) = (f.PixelWidth, f.PixelHeight);
            var px = new byte[w * h * 4];
            f.CopyPixels(px, w * 4, 0);
            bool Row(int y)
            {
                var n = 0;
                for (var x = 0; x < w; x++) if (px[(y * w + x) * 4 + 3] > 40 && ++n > 1) return true;
                return false;
            }
            var top = 0;
            while (top < h && !Row(top)) top++;
            if (top == h) return (0, 1);
            var bottom = h - 1;
            while (bottom > top && !Row(bottom)) bottom--;
            return (top / (double)h, (bottom + 1) / (double)h);
        }
        catch { return (0, 1); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Source is not { Width: > 0, Height: > 0 } s || ActualWidth <= 0 || ActualHeight <= 0) return;
        var k = Math.Min(ActualWidth / s.Width, ActualHeight / s.Height);
        var r = new Rect((ActualWidth - s.Width * k) / 2, (ActualHeight - s.Height * k) / 2, s.Width * k, s.Height * k);
        if (Progress < 0) { dc.DrawImage(s, r); return; }
        _span ??= Span(s);
        var (top, bottom) = _span.Value;
        var y = r.Top + r.Height * (bottom - (bottom - top) * Math.Clamp(Progress, 0, 1));
        dc.PushOpacity(0.22);
        dc.DrawImage(s, r);
        dc.Pop();
        dc.PushClip(new RectangleGeometry(new Rect(r.Left, y, r.Width, Math.Max(0, r.Bottom - y))));
        dc.DrawImage(s, r);
        dc.Pop();
        if (Progress is > 0 and < 1 && TryFindResource("BrandEmberBrush") is Brush heat)
            dc.DrawRectangle(heat, null, new Rect(r.Left + r.Width * 0.08, y - 1, r.Width * 0.84, 2));
    }
}
