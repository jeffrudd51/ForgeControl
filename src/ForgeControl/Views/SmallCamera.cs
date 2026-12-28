using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// The other camera as a small picture in a corner of the big one: a click swaps the two, a drag puts it in the nearest
/// corner. A Thumb, so dragging it never starts moving the printer card.
/// </summary>
public sealed class SmallCamera : Thumb
{
    const double Gap = 10;
    readonly TranslateTransform _moved = new();
    double _travel;

    public SmallCamera()
    {
        var picture = new FrameworkElementFactory(typeof(Border));
        picture.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        picture.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0xEE, 0xEA, 0xE0)));
        picture.SetValue(Border.BackgroundProperty, Brushes.Black);
        var image = new FrameworkElementFactory(typeof(Image));
        image.SetBinding(Image.SourceProperty, new Binding(nameof(PrinterViewModel.SmallFrame)));
        image.SetValue(Image.StretchProperty, Stretch.Uniform);
        picture.AppendChild(image);
        Template = new ControlTemplate(typeof(Thumb)) { VisualTree = picture };
        Cursor = System.Windows.Input.Cursors.Hand;
        ToolTip = "Click to swap the two cameras, or drag this to another corner";
        System.Windows.Automation.AutomationProperties.SetName(this, "Swap the two cameras");
        RenderTransform = _moved;
        SetBinding(CornerProperty, new Binding(nameof(PrinterViewModel.SmallCorner)));
        Loaded += (_, _) => Place();
        DragStarted += (_, _) => _travel = 0;
        DragDelta += (_, e) =>
        {
            _moved.X += e.HorizontalChange;
            _moved.Y += e.VerticalChange;
            _travel = Math.Max(_travel, Math.Abs(_moved.X) + Math.Abs(_moved.Y));
        };
        DragCompleted += (_, e) => Dropped(e.Canceled);
        KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) { Swap(); e.Handled = true; } };
        Focusable = true;
    }

    public static readonly DependencyProperty CornerProperty = DependencyProperty.Register(nameof(Corner), typeof(int), typeof(SmallCamera),
        new PropertyMetadata(2, (d, _) => ((SmallCamera)d).Place()));
    /// <summary>0 top left, 1 top right, 2 bottom left, 3 bottom right.</summary>
    public int Corner { get => (int)GetValue(CornerProperty); set => SetValue(CornerProperty, value); }

    void Place()
    {
        HorizontalAlignment = Corner % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        VerticalAlignment = Corner < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Margin = new Thickness(Gap);
    }

    /// <summary>A quarter of the big picture's width, in the cameras' own shape.</summary>
    protected override Size MeasureOverride(Size available)
    {
        var w = double.IsInfinity(available.Width) ? 180 : Math.Clamp((available.Width + 2 * Gap) * 0.26, 90, 420);
        var size = new Size(w, w * 9 / 16);
        base.MeasureOverride(size);
        return size;
    }

    /// <summary>The corner nearest to a point in a picture this big.</summary>
    internal static int Nearest(Point p, double width, double height) => (p.X > width / 2 ? 1 : 0) + (p.Y > height / 2 ? 2 : 0);

    void Dropped(bool canceled)
    {
        var center = VisualParent is FrameworkElement area
            ? (Where: TranslatePoint(new Point(ActualWidth / 2, ActualHeight / 2), area), area.ActualWidth, area.ActualHeight) : default;
        _moved.X = _moved.Y = 0;
        if (canceled) return;
        if (_travel < 6) { Swap(); return; }
        if (DataContext is PrinterViewModel p) p.SmallCorner = Nearest(center.Where, center.ActualWidth, center.ActualHeight);
    }

    void Swap() { if (DataContext is PrinterViewModel p) p.SwitchCameraCommand.Execute(null); }
}
