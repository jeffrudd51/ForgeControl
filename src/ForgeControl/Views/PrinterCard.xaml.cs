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
        BarFit.Attach(HeaderBar, HeaderButtons, 172);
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

    void Camera_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && Vm != null) CameraWindow.Open(Vm, fullScreen: true);
    }

    void StartLater_Click(object sender, RoutedEventArgs e) => Vm?.StartNextLater?.Invoke((FrameworkElement)sender);

    void Small_Click(object sender, RoutedEventArgs e) { if (Vm is { } p) p.SmallPicture = !p.SmallPicture; }

    void PopOut_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) CameraWindow.Open(Vm, fullScreen: false);
    }

    void FullScreen_Click(object sender, RoutedEventArgs e)
    {
        if (Vm != null) CameraWindow.Open(Vm, fullScreen: true);
    }

    void DryBed_Click(object sender, RoutedEventArgs e) { if (DataContext is PrinterViewModel p) DryerWindow.Open(p, -1); }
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
