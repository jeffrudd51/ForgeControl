using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ForgeControl.Views;

/// <summary>
/// The app's own notification card, bottom-right of the main screen: shows the camera snapshot and
/// job thumbnail (which Windows notifications can't show on every PC), never takes keyboard focus,
/// stacks upward when several arrive.
/// </summary>
public partial class AlertPopup : Window
{
    static readonly List<AlertPopup> Open = new();

    readonly string _printer;
    readonly Action<string, string> _activate;
    readonly DispatcherTimer? _timer;
    string _primaryAction = "camera";

    public static void Show(string printer, string heading, string body, string? snapshotPath, string? thumbPath,
                            bool sticky, (string Label, string Action)? primary, Action<string, string> activate)
    {
        var p = new AlertPopup(printer, heading, body, snapshotPath, thumbPath, sticky, primary, activate);
        Open.Add(p);
        p.Show();
    }

    AlertPopup(string printer, string heading, string body, string? snapshotPath, string? thumbPath,
               bool sticky, (string Label, string Action)? primary, Action<string, string> activate)
    {
        InitializeComponent();
        _printer = printer;
        _activate = activate;
        Source.Text = $"ForgeControl  ·  {printer}  ·  {DateTime.Now:h:mm tt}";
        Heading.Text = heading;
        Body.Text = body;
        _primaryAction = primary?.Action ?? "camera";
        CameraButton.Content = primary?.Label;
        CameraButton.Visibility = primary != null ? Visibility.Visible : Visibility.Collapsed;

        Snapshot.Source = Load(snapshotPath);
        SnapshotBox.Visibility = Snapshot.Source != null ? Visibility.Visible : Visibility.Collapsed;
        Thumb.Source = Load(thumbPath);
        ThumbBox.Visibility = Thumb.Source != null ? Visibility.Visible : Visibility.Collapsed;

        // Every card closes by itself: news after 12 s, failures and problems after a minute (longer to notice).
        // Hovering holds it open.
        _timer = new DispatcherTimer { Interval = sticky ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(12) };
        _timer.Tick += (_, _) => FadeOut();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();

        SourceInitialized += (_, _) =>
        {
            // Never take focus from whatever you're typing in.
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        };
        Loaded += (_, _) =>
        {
            Restack();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            _timer?.Start();
        };
        Closed += (_, _) =>
        {
            Open.Remove(this);
            Restack();
        };
    }

    static BitmapImage? Load(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(path);
            img.DecodePixelWidth = 720;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    /// <summary>Newest at the bottom, older ones pushed up; drop the oldest if they'd go off screen.</summary>
    static void Restack()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom;
        var overflow = new List<AlertPopup>();
        for (var i = Open.Count - 1; i >= 0; i--)
        {
            var p = Open[i];
            if (!p.IsLoaded) continue;
            var h = p.ActualHeight;
            if (bottom - h < area.Top) { overflow.Add(p); continue; }
            p.Left = area.Right - p.ActualWidth;
            p.Top = bottom - h;
            bottom -= h - 6;
        }
        foreach (var p in overflow) p.Dispatcher.BeginInvoke(p.Close);
    }

    void FadeOut()
    {
        _timer?.Stop();
        var a = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(220));
        a.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, a);
    }

    void Body_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<System.Windows.Controls.Button>(d) != null) return;
        _activate(_printer, "open");
        Close();
    }

    void Camera_Click(object sender, RoutedEventArgs e) { _activate(_printer, _primaryAction); Close(); }
    void Open_Click(object sender, RoutedEventArgs e) { _activate(_printer, "open"); Close(); }
    void Close_Click(object sender, RoutedEventArgs e) => FadeOut();

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null && d is not T) d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
