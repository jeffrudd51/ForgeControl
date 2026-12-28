using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Views;

/// <summary>
/// A filament spool seen from the side: the plastic flange, the filament wound in its color, and the hub. The wound part
/// shrinks as the spool empties (<see cref="Left"/>), and the spool being printed from glows (<see cref="Hot"/>). Empty
/// slots get a dashed outline.
/// </summary>
public sealed class Spool : FrameworkElement
{
    static DependencyProperty Prop(string name, Type type, object? value) => DependencyProperty.Register(name, type, typeof(Spool),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColorProperty = Prop(nameof(Color), typeof(Brush), null);
    public static readonly DependencyProperty IsEmptyProperty = Prop(nameof(IsEmpty), typeof(bool), false);
    public static readonly DependencyProperty LeftProperty = Prop(nameof(Left), typeof(double), 1.0);
    public static readonly DependencyProperty HotProperty = Prop(nameof(Hot), typeof(bool), false);
    // The plastic follows the look, so it is drawn again when that switches.
    static readonly DependencyProperty FlangeProperty = Prop("Flange", typeof(Brush), Brushes.Black);
    static readonly DependencyProperty EdgeProperty = Prop("Edge", typeof(Brush), Brushes.Gray);
    static readonly DependencyProperty HubProperty = Prop("Hub", typeof(Brush), Brushes.DimGray);
    static readonly DependencyProperty HoleProperty = Prop("Hole", typeof(Brush), Brushes.Black);

    public Brush? Color { get => (Brush?)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public bool IsEmpty { get => (bool)GetValue(IsEmptyProperty); set => SetValue(IsEmptyProperty, value); }
    /// <summary>How full it is, 0 to 1.</summary>
    public double Left { get => (double)GetValue(LeftProperty); set => SetValue(LeftProperty, value); }
    public bool Hot { get => (bool)GetValue(HotProperty); set => SetValue(HotProperty, value); }

    public Spool()
    {
        SetResourceReference(FlangeProperty, "SpoolFlangeBrush");
        SetResourceReference(EdgeProperty, "SpoolEdgeBrush");
        SetResourceReference(HubProperty, "SpoolHubBrush");
        SetResourceReference(HoleProperty, "SpoolHoleBrush");
    }

    /// <summary>The wound filament's edge for a spool this full: the same area of filament per gram, from the hub out.</summary>
    internal static double Wound(double left, double hub, double full) =>
        Math.Sqrt(hub * hub + (full * full - hub * hub) * Math.Clamp(left, 0.03, 1));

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
        Brush Get(DependencyProperty p) => (Brush)GetValue(p);
        var (flange, edge, hub, hole) = (Get(FlangeProperty), Get(EdgeProperty), Get(HubProperty), Get(HoleProperty));

        var ring = Math.Max(1, r * 0.06);
        var hot = Hot && TryFindResource("BrandEmberBrush") is Brush heat ? heat : null;
        dc.DrawEllipse(flange, new Pen(hot ?? edge, hot != null ? ring : Math.Max(1, r * 0.03)), c, r - ring / 2, r - ring / 2);

        var full = r * 0.88;
        var inner = r * 0.37;
        if (IsEmpty || Color == null)
            dc.DrawEllipse(null, new Pen(edge, Math.Max(1, r * 0.03)) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, c, r * 0.68, r * 0.68);
        else
        {
            var outer = Wound(Left, inner, full);
            var dark = Color is SolidColorBrush { Color: var k } && k.R * 0.3 + k.G * 0.59 + k.B * 0.11 < 60;
            // An edge in the plastic's own gray, so black on dark and white on light still read as filament.
            dc.DrawEllipse(Color, new Pen(edge, 0.8), c, outer, outer);
            var turn = new Pen(new SolidColorBrush(dark ? System.Windows.Media.Color.FromArgb(0x38, 255, 255, 255) : System.Windows.Media.Color.FromArgb(0x30, 0, 0, 0)), Math.Max(0.6, r * 0.014));
            for (var wr = inner + r * 0.075; wr < outer - 1; wr += r * 0.075) dc.DrawEllipse(null, turn, c, wr, wr);
        }

        dc.DrawEllipse(hub, null, c, inner, inner);
        for (var k = 0; k < 6; k++)
        {
            var a = k * Math.PI / 3;
            dc.DrawEllipse(hole, null, new Point(c.X + Math.Cos(a) * inner * 0.62, c.Y + Math.Sin(a) * inner * 0.62), inner * 0.15, inner * 0.15);
        }
        dc.DrawEllipse(hole, null, c, inner * 0.3, inner * 0.3);
    }
}
