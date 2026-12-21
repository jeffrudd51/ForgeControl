using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

public partial class PrinterCard : UserControl
{
    public PrinterCard()
    {
        InitializeComponent();
        // Calibration line: when shown, when the wizard saves something, and every minute (spools come and go).
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => ShowCalibration();
        void Changed() => Dispatcher.BeginInvoke(ShowCalibration);
        Loaded += (_, _) => { timer.Start(); Calibration.Changed += Changed; ShowCalibration(); };
        Unloaded += (_, _) => { timer.Stop(); Calibration.Changed -= Changed; };
        DataContextChanged += (_, _) => ShowCalibration();
        var normal = CalibRow.Background;
        var hover = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xE6, 0, 0, 0));
        CalibRow.MouseEnter += (_, _) => CalibRow.Background = hover;
        CalibRow.MouseLeave += (_, _) => CalibRow.Background = normal;
        System.Windows.Automation.AutomationProperties.SetName(CalibRow, "Calibration status");
    }

    PrinterViewModel? Vm => DataContext as PrinterViewModel;

    // ---- narrower or wider cards: the grip on the right side and in the bottom-right corner ----------

    MainWindow? Host => Window.GetWindow(this) as MainWindow;

    /// <summary>The pointer's place in the main window, which does not move while a card grows or shrinks.</summary>
    double PointerX => Host is { } w ? Mouse.GetPosition(w).X : 0;

    void Grip_DragStarted(object sender, DragStartedEventArgs e) => Host?.StartCardResize(PointerX, DataContext);

    // The pointer's place, not e.HorizontalChange: the grip moves when the card grows, so a card further along a
    // row would count the card's own movement as drag too, and the width would jitter and run away.
    void Grip_DragDelta(object sender, DragDeltaEventArgs e) => Host?.ResizeCards(PointerX);

    void Grip_DragCompleted(object sender, DragCompletedEventArgs e) => Host?.FinishCardResize();
    CalibrationSummary? _calib;

    void ShowCalibration()
    {
        if (Vm is not { IsOnline: true } p || !p.Features.Calibration) { CalibRow.Visibility = Visibility.Collapsed; return; }
        try { _calib = CalibrationStatus.For(p, App.Settings.IsClient); }
        catch (Exception ex) { Log.Warn($"{p.Name}: calibration status", ex); CalibRow.Visibility = Visibility.Collapsed; return; }
        // Only when something's left, and not over a print: a calibrated or busy printer's camera stays clear.
        CalibRow.Visibility = _calib.AllGood || p.PrintState is "printing" or "paused" ? Visibility.Collapsed : Visibility.Visible;
        CalibText.Text = _calib.Text;
        CalibRow.ToolTip = "Click to carry on in the calibration wizard";
    }

    // Not the camera's: a click here opens the wizard, a double-click doesn't go full screen.
    void Calib_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    void Calib_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } p || !p.Features.Calibration) return;
        var c = _calib;
        if (c is { Head: { } h }) CalibrationWizardPane.Open(p, h);
        else CalibrationWizardPane.Open(p, printerMode: c?.PrinterSide == true);
    }

    void Camera_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && Vm != null) CameraWindow.Open(Vm, fullScreen: true);
    }

    void PopOut_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) CameraWindow.Open(Vm, fullScreen: false);
    }

    void FullScreen_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) CameraWindow.Open(Vm, fullScreen: true);
    }

    void Details_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) PrinterWindow.Open(Vm);
    }

    void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) SkipPartsWindow.Open(Vm);
    }

    /// <summary>The printer's own remote screen page (/screen/), in the browser.</summary>
    void Screen_Click(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Vm.WebUrl("screen/")) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn($"Couldn't open {Vm.Name}'s screen page", ex); }
    }
}
