using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>Shown for a moment while ForgeControl's main window opens (the slicer goes on loading in the Slicer tab).</summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        var s = App.Settings;
        var version = AppVersion.TryParse(Installer.Version, out var v) ? v.Display : Installer.Version;
        VersionText.Text = s.IsHub ? $"Server · {version}" : s.IsClient ? $"Client · {version}" : version;
        MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { } };

        Backdrop.SizeChanged += (_, e) =>
            Backdrop.Clip = new RectangleGeometry(new Rect(e.NewSize), 16, 16);

        // The ember runs the length of the track, again and again, easing in and out like a moving head.
        Track.SizeChanged += (_, e) =>
        {
            var run = new DoubleAnimation(-Ember.Width, e.NewSize.Width, TimeSpan.FromSeconds(1.6))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                RepeatBehavior = RepeatBehavior.Forever,
            };
            EmberX.BeginAnimation(TranslateTransform.XProperty, run);
        };
    }

    public string Step { set => StepText.Text = value; }
}
