using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Views;

/// <summary>
/// A filament spool standing at an angle: two plastic flanges with the filament wound between them in its color. The wound
/// part shrinks to the core as the spool empties (<see cref="Left"/>), and the spool being printed from glows
/// (<see cref="Hot"/>). Empty slots get a dashed outline. The phone page draws the same shape (PhonePage's spool()).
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

    /// <summary>The wound filament's edge for a spool this full, straight from the core to full, so half left looks half. (A real spool
    /// winds by area, but then 90% cannot be told from full.)</summary>
    internal static double Wound(double left, double hub, double full) =>
        hub + (full - hub) * Math.Clamp(left, 0.03, 1);

    protected override Size MeasureOverride(Size available)
    {
        var s = double.IsInfinity(available.Width) ? 56 : Math.Min(available.Width, double.IsInfinity(available.Height) ? available.Width : available.Height);
        return new Size(s, s);
    }

    // The shape, for a spool one unit in radius: where the flanges stand, how narrow a circle looks from here, the plastic's thickness.
    const double Back = -0.56, Front = 0.42, Squash = 0.4, Thick = 0.08, Flange = 0.94, Core = 0.26, Full = 0.87;

    protected override void OnRender(DrawingContext dc)
    {
        var r = Math.Min(ActualWidth, ActualHeight) / 2;
        if (r <= 2) return;
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        Brush Get(DependencyProperty p) => (Brush)GetValue(p);
        var (flange, edge, hub, hole) = (Get(FlangeProperty), Get(EdgeProperty), Get(HubProperty), Get(HoleProperty));
        Point At(double x, double y) => new(cx + x * r, cy + y * r);
        void Disc(Brush? fill, Pen? pen, double x, double size) => dc.DrawEllipse(fill, pen, At(x, 0), size * Squash * r, size * r);
        // What a drum between the flanges covers: its far end bulges left, its near end is under the front flange.
        Geometry Drum(double size)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(At(Back, -size), true, true);
                s.LineTo(At(Front, -size), true, false);
                s.ArcTo(At(Front, size), new Size(size * Squash * r, size * r), 0, false, SweepDirection.Clockwise, true, false);
                s.LineTo(At(Back, size), true, false);
                s.ArcTo(At(Back, -size), new Size(size * Squash * r, size * r), 0, false, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        var line = Math.Max(0.8, r * 0.03);
        if (IsEmpty || Color == null)
        {
            var dash = new Pen(edge, line) { DashStyle = new DashStyle([3, 3], 0) };
            Disc(null, dash, Back, Flange);
            dc.DrawLine(dash, At(Back + Core * Squash, -Core), At(Front - Flange * Squash * 0.93, -Core));
            dc.DrawLine(dash, At(Back + Core * Squash, Core), At(Front - Flange * Squash * 0.93, Core));
            Disc(null, dash, Front + Thick, Flange);
            Disc(null, new Pen(edge, line), Front + Thick, Core * 0.6);
            return;
        }

        var hot = Hot && TryFindResource("BrandEmberBrush") is Brush heat ? heat : null;
        var rim = new Pen(hot ?? edge, hot != null ? Math.Max(1.2, r * 0.055) : line);

        // The far flange: its edge, then the face the filament is wound against.
        Disc(edge, rim, Back - Thick, Flange);
        Disc(flange, rim, Back, Flange);

        // The core, and the filament on it.
        dc.DrawGeometry(hub, null, Drum(Core));
        var wound = Wound(Left, Core, Full);
        var dark = Color is SolidColorBrush { Color: var k } && k.R * 0.3 + k.G * 0.59 + k.B * 0.11 < 60;
        var body = Drum(wound);
        dc.DrawGeometry(Color, new Pen(edge, 0.8), body);
        // The turns lie side by side, following the drum.
        byte tone = dark ? (byte)255 : (byte)0;
        var turn = new Pen(new SolidColorBrush(System.Windows.Media.Color.FromArgb(dark ? (byte)0x30 : (byte)0x38, tone, tone, tone)), Math.Max(0.6, r * 0.016));
        var step = Math.Max(0.075, 2.6 / r);
        var turns = new StreamGeometry();
        using (var s = turns.Open())
            for (var x = Back + step; x < Front; x += step)
            {
                s.BeginFigure(At(x, wound), false, false);
                s.ArcTo(At(x, -wound), new Size(wound * Squash * r, wound * r), 0, false, SweepDirection.Clockwise, true, false);
            }
        dc.PushClip(body);
        dc.DrawGeometry(null, turn, turns);
        dc.Pop();
        // Round: light from above, shade below.
        static GradientStop Stop(byte a, byte v, double at) => new(System.Windows.Media.Color.FromArgb(a, v, v, v), at);
        dc.DrawGeometry(new LinearGradientBrush([Stop(0x38, 0, 0), Stop(0, 255, 0.12), Stop(dark ? (byte)0x40 : (byte)0x5C, 255, 0.27), Stop(0, 255, 0.46), Stop(0, 0, 0.55), Stop(0x78, 0, 1)], 90), null, body);

        // The near flange: windows show how far the filament reaches, as on a real one.
        var face = Front + Thick;
        Geometry plate = new EllipseGeometry(At(face, 0), Flange * Squash * r, Flange * r);
        var windows = new StreamGeometry();
        using (var s = windows.Open())
            for (var i = 0; i < 3; i++)
            {
                double from = (i * 120 - 90 + 17) * Math.PI / 180, to = (i * 120 + 30 - 17) * Math.PI / 180;
                Point On(double size, double a) => At(face + Math.Cos(a) * size * Squash, Math.Sin(a) * size);
                const double near = 0.4, far = 0.82;
                s.BeginFigure(On(far, from), true, true);
                s.ArcTo(On(far, to), new Size(far * Squash * r, far * r), 0, false, SweepDirection.Clockwise, true, true);
                s.LineTo(On(near, to), true, true);
                s.ArcTo(On(near, from), new Size(near * Squash * r, near * r), 0, false, SweepDirection.Counterclockwise, true, true);
            }
        dc.PushClip(plate);
        Disc(flange, null, face, Flange);
        Disc(Color, null, Front, wound);
        Disc(new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x30, 0, 0, 0)), new Pen(edge, Math.Max(0.8, r * 0.02)), Front, wound);
        dc.Pop();
        plate = new CombinedGeometry(GeometryCombineMode.Exclude, plate, windows);
        // Its edge shows on the left, where it is seen past the face.
        dc.DrawGeometry(edge, null, new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(At(Front, 0), Flange * Squash * r, Flange * r), new EllipseGeometry(At(face, 0), Flange * Squash * r, Flange * r)));
        dc.DrawGeometry(hub, new Pen(edge, Math.Max(0.6, r * 0.018)), plate);
        Disc(null, rim, face, Flange);
        Disc(hole, new Pen(edge, Math.Max(0.6, r * 0.018)), face, 0.2);
    }
}
