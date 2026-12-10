using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Views;

/// <summary>
/// A filament spool seen from the side: dark flange, the filament wound in its color (with a little
/// shading and winding lines), and the hub. Empty slots get a dashed outline.
/// </summary>
public sealed class Spool : FrameworkElement
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Brush), typeof(Spool), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.Register(
        nameof(IsEmpty), typeof(bool), typeof(Spool), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Color
    {
        get => (Brush?)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public bool IsEmpty
    {
        get => (bool)GetValue(IsEmptyProperty);
        set => SetValue(IsEmptyProperty, value);
    }

    static readonly Brush Flange = Frozen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2B, 0x2D, 0x31)));
    static readonly Pen FlangeEdge = FrozenPen(System.Windows.Media.Color.FromArgb(0x90, 0x80, 0x80, 0x80), 1);
    static readonly Brush Hub = Frozen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3C, 0x3F, 0x45)));
    static readonly Pen HubEdge = FrozenPen(System.Windows.Media.Color.FromArgb(0xA0, 0x90, 0x90, 0x90), 1);
    static readonly Brush Hole = Frozen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x16, 0x17, 0x19)));
    static readonly Pen Winding = FrozenPen(System.Windows.Media.Color.FromArgb(0x30, 0, 0, 0), 0.8);
    static readonly Pen EmptyEdge = FrozenPen(System.Windows.Media.Color.FromArgb(0x90, 0x90, 0x90, 0x90), 1.2, dashed: true);
    // A light rim around the filament so black and dark colors still read as a spool on a dark background.
    static readonly Pen FilamentEdge = FrozenPen(System.Windows.Media.Color.FromArgb(0x70, 0xC8, 0xC8, 0xC8), 1.2);

    // Light from the top left: a highlight and a soft shadow over the filament.
    static readonly Brush Shading = Frozen(new RadialGradientBrush
    {
        GradientOrigin = new Point(0.3, 0.25),
        Center = new Point(0.45, 0.4),
        RadiusX = 0.75,
        RadiusY = 0.75,
        GradientStops =
        {
            new GradientStop(System.Windows.Media.Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), 0),
            new GradientStop(System.Windows.Media.Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.45),
            new GradientStop(System.Windows.Media.Color.FromArgb(0x50, 0x00, 0x00, 0x00), 1),
        },
    });

    static Brush Frozen(Brush b) { b.Freeze(); return b; }

    static Pen FrozenPen(System.Windows.Media.Color c, double w, bool dashed = false)
    {
        var p = new Pen(new SolidColorBrush(c), w);
        if (dashed) p.DashStyle = new DashStyle(new double[] { 3, 2 }, 0);
        p.Freeze();
        return p;
    }

    protected override Size MeasureOverride(Size available)
    {
        var s = double.IsInfinity(available.Width) ? 56 : Math.Min(available.Width, double.IsInfinity(available.Height) ? available.Width : available.Height);
        return new Size(s, s);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var r = Math.Min(ActualWidth, ActualHeight) / 2;
        if (r <= 2) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);

        // Flange
        dc.DrawEllipse(Flange, FlangeEdge, c, r - 0.5, r - 0.5);

        var outer = r * 0.86;   // filament outer edge
        var inner = r * 0.42;   // hub edge
        if (IsEmpty || Color == null)
        {
            dc.DrawEllipse(null, EmptyEdge, c, outer, outer);
        }
        else
        {
            dc.DrawEllipse(Color, null, c, outer, outer);
            for (var k = 1; k <= 3; k++)
            {
                var wr = inner + (outer - inner) * k / 4.0;
                dc.DrawEllipse(null, Winding, c, wr, wr);
            }
            dc.DrawEllipse(Shading, FilamentEdge, c, outer, outer);
        }

        // Hub with three spokes' worth of holes, and the center hole
        dc.DrawEllipse(Hub, HubEdge, c, inner, inner);
        for (var k = 0; k < 3; k++)
        {
            var a = Math.PI / 2 + k * 2 * Math.PI / 3;
            var hp = new Point(c.X + Math.Cos(a) * inner * 0.62, c.Y - Math.Sin(a) * inner * 0.62);
            dc.DrawEllipse(Hole, null, hp, inner * 0.17, inner * 0.17);
        }
        dc.DrawEllipse(Hole, HubEdge, c, inner * 0.3, inner * 0.3);
    }
}
