using System.Windows;
using System.Windows.Input;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>A printer's camera in its own window: resizable, full screen (F11) and optionally always on top.</summary>
public partial class CameraWindow : Window
{
    static readonly Dictionary<PrinterViewModel, CameraWindow> OpenWindows = new();

    readonly PrinterViewModel _vm;
    bool _fullScreen;
    WindowState _restoreState;

    public static void Open(PrinterViewModel vm, bool fullScreen)
    {
        if (!OpenWindows.TryGetValue(vm, out var w))
        {
            w = new CameraWindow(vm) { Owner = Application.Current.MainWindow };
            OpenWindows[vm] = w;
            w.Show();
        }
        w.SetFullScreen(fullScreen);
        w.Activate();
    }

    CameraWindow(PrinterViewModel vm)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _vm = vm;
        DataContext = vm;
        Title = $"{vm.Name} · Camera";
        vm.PopoutOpened();
        Closed += (_, _) =>
        {
            OpenWindows.Remove(vm);
            vm.PopoutClosed();
        };
    }

    void SetFullScreen(bool on)
    {
        if (on == _fullScreen) return;
        _fullScreen = on;
        if (on)
        {
            _restoreState = WindowState;
            WindowState = WindowState.Normal; // required before changing style, or the taskbar stays visible
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            FullScreenIcon.Text = "";
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _restoreState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            FullScreenIcon.Text = "";
        }
    }

    void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11) SetFullScreen(!_fullScreen);
        else if (e.Key == Key.Escape)
        {
            if (_fullScreen) SetFullScreen(false);
            else Close();
        }
    }

    void Video_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) SetFullScreen(!_fullScreen);
    }

    void FullScreen_Click(object sender, RoutedEventArgs e) => SetFullScreen(!_fullScreen);
    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Pin_Changed(object sender, RoutedEventArgs e) => Topmost = PinButton.IsChecked == true;
}
