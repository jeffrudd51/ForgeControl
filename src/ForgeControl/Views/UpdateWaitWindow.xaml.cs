using System.Windows;
using System.Windows.Threading;

namespace ForgeControl.Views;

/// <summary>
/// Shown while an update closes the running copy and installs over it. Without it a wait looked like a failed
/// update: the installer asks the app to quit and waits for as long as it takes, with nothing on screen.
/// It closes the window by dismissing it, or by the update closing it when the work is done; the update carries on
/// either way.
/// </summary>
public partial class UpdateWaitWindow : Window
{
    readonly DispatcherTimer _late = new() { Interval = TimeSpan.FromSeconds(30) };

    public UpdateWaitWindow()
    {
        InitializeComponent();
        // Closing can take a while: the old copy waits while the Slicer tab has unsaved work (its update bar says so).
        // Look again every 30 s: while it waits, say what it waits for; otherwise say the old copy is still awake.
        _late.Tick += (_, _) =>
        {
            if (Services.UpdateWait.IsWaiting)
            {
                Headline.Text = "Waiting for the slicer";
                Detail.Text = Services.UpdateWait.Line;
                return;
            }
            _late.Stop();
            Headline.Text = "ForgeControl did not close";
            Detail.Text = "The old copy is still awake. Close its window, or choose Exit in its tray icon, and the update carries on.";
        };
        _late.Start();
    }

    /// <summary>The old copy has gone; the new one is being put in place (any thread).</summary>
    public void SayInstalling()
    {
        _late.Stop();
        Headline.Text = "Installing ForgeControl…";
        Detail.Text = "The new version is going in, hot from the forge. ForgeControl starts again by itself, so you can put the kettle on.";
    }

    /// <summary>The update failed. Nobody may be looking (a server), so the window says why and the setup closes
    /// it after a while instead of waiting for a click (any thread).</summary>
    public void SayFailed(string why)
    {
        _late.Stop();
        Headline.Text = "The update did not finish";
        Detail.Text = why;
    }
}
