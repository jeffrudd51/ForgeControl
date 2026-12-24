using System.Diagnostics;
using System.Windows;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>ForgeControl-Setup.exe (install or update) and "ForgeControl.exe --uninstall" (Settings → Apps).</summary>
public partial class InstallWindow : Window
{
    readonly bool _uninstall;
    readonly bool _isInstalled = Installer.IsInstalled;

    /// <summary>Shows the window; returns when it's closed. The app exits afterwards either way.</summary>
    public static void Run(bool uninstall) => new InstallWindow(uninstall).ShowDialog();

    InstallWindow(bool uninstall)
    {
        InitializeComponent();
        _uninstall = uninstall;
        var installed = Installer.InstalledVersion;
        // Testing only (FORGECONTROL_TEST_SETUP=new|update|reinstall): shows that screen; Install does nothing.
        var preview = Environment.GetEnvironmentVariable("FORGECONTROL_TEST_SETUP");
        if (preview is { Length: > 0 })
        {
            installed = preview == "new" ? null : preview == "update" ? "0.9.47" : Installer.Version;
            _isInstalled = preview != "new";
            GoButton.IsEnabled = false;
        }
        static string Pretty(string v) => AppVersion.TryParse(v, out var p) ? p.Display : v;
        // What the installed copy is: ForgeControl Server, ForgeControl Client or ForgeControl.
        var name = Installer.HasOldSettings ? AppSettings.Load().ProductName : "ForgeControl";
        if (uninstall)
        {
            Title = $"Uninstall {name}";
            Heading.Text = $"Uninstall {name}";
            VersionText.Text = $"Version {Pretty(installed ?? Installer.Version)}";
            Body.Text = "This removes ForgeControl from this PC, including its Start menu entry and automatic startup. "
                      + "Your Library and its projects are not affected.";
            Features.Visibility = Visibility.Collapsed;
            RemoveSettingsBox.Visibility = RemoveWorkBox.Visibility = Visibility.Visible;
            GoButton.Content = "Uninstall";
            return;
        }

        if (_isInstalled && installed == Installer.Version)
        {
            Title = "ForgeControl Setup";
            Heading.Text = $"Reinstall {name}";
            VersionText.Text = $"Version {Pretty(Installer.Version)} is already installed";
            Body.Text = "Reinstalling repairs the installation of ForgeControl on this PC. Your settings, paired devices and Library are kept. "
                      + "If ForgeControl is running, it will close and restart automatically.";
            Features.Visibility = Visibility.Collapsed;
            GoButton.Content = "Reinstall";
        }
        else if (_isInstalled)
        {
            // From the old line (1.0.x and before) to the restarted numbering: say what comes along.
            var fromOldLine = AppVersion.TryParse(installed, out var was) && was.IsOldLine;
            Title = "ForgeControl Setup";
            Heading.Text = fromOldLine ? $"Move {name} to the alpha" : $"Update {name}";
            VersionText.Text = installed == null ? $"Version {Pretty(Installer.Version)}" : $"Version {Pretty(installed)}  →  {Pretty(Installer.Version)}";
            Body.Text = fromOldLine
                ? "ForgeControl's version numbers start again at 0.1.0 with this alpha. Everything you've set up comes along: "
                  + "your printers, Library, queue, spools, filament calibrations, paired PCs, phone alerts and settings. "
                  + "If ForgeControl is running, it will close and restart automatically once the update is complete."
                : "A new version of ForgeControl is ready to install. Your settings, paired devices and Library are kept. "
                  + "If ForgeControl is running, it will close and restart automatically once the update is complete.";
            Features.Visibility = Visibility.Collapsed;
            GoButton.Content = "Update";
        }
        else
        {
            Heading.Text = "Welcome to ForgeControl";
            VersionText.Text = $"Version {Pretty(Installer.Version)}";
            Body.Text = "Your print management solution for Snapmaker U1 and Anycubic Kobra printers. Monitor and control your printers, and keep a "
                      + "Library of your projects ready to print again, all in one place.";
        }
        WhereText.Text = $"ForgeControl will be installed for your Windows account in {Installer.InstallDir}. No administrator rights "
                       + "are required, and it can be removed at any time from Windows Settings › Apps.";
        if (_isInstalled) WhereText.Text = $"Installed in {Installer.InstallDir}.";
        if (Installer.HasOldSettings)
        {
            // Never ticked for you: settings kept from an earlier install (or left by its uninstall) come back unless you say so.
            FreshBox.Visibility = Visibility.Visible;
        }
    }

    async void Go_Click(object sender, RoutedEventArgs e)
    {
        GoButton.IsEnabled = CancelButton.IsEnabled = false;
        try
        {
            StatusText.Text = "Closing ForgeControl…";
            // The old copy waits while the Slicer tab has unsaved work: wait with it, with no time limit while it waits.
            var closed = false;
            var giveUp = DateTime.UtcNow.AddSeconds(15);
            var waitingSaid = false;
            while (!(closed = await Task.Run(() => Installer.CloseRunningCopy(TimeSpan.FromSeconds(1)))))
            {
                if (Services.UpdateWait.IsWaiting)
                {
                    if (!waitingSaid)
                    {
                        waitingSaid = true;
                        StatusText.Text = _uninstall
                            ? "Waiting for the slicer: save or close your work in the Slicer tab. ForgeControl closes as soon as you do."
                            : "Waiting for the slicer: save or close your work in the Slicer tab. The update installs as soon as you do.";
                    }
                    giveUp = DateTime.UtcNow.AddSeconds(15);   // once it stops waiting, the usual 15 s applies
                    continue;
                }
                if (DateTime.UtcNow >= giveUp) break;
            }
            if (!closed)
            {
                StatusText.Text = "ForgeControl is still running. Please close it from its tray icon (right-click › Exit) and try again.";
                GoButton.IsEnabled = CancelButton.IsEnabled = true;
                return;
            }

            if (_uninstall)
            {
                Installer.Uninstall(RemoveSettingsBox.IsChecked == true, RemoveWorkBox.IsChecked == true);
                StatusText.Text = "ForgeControl has been removed from this PC.";
                await Task.Delay(1500);
                Close();
                return;
            }

            if (FreshBox.IsChecked == true)
            {
                StatusText.Text = "Setting the existing settings aside…";
                var moved = await Task.Run(Installer.StartFresh);
                if (moved.Length > 0) StatusText.Text = $"The previous settings were saved in {moved}.";
            }
            StatusText.Text = Installer.IsInstalled ? "Updating ForgeControl…" : "Installing ForgeControl…";
            var slicer = await Task.Run(Installer.Install);
            StatusText.Text = slicer ? "Complete. Starting ForgeControl…"
                : "ForgeControl is installed, but its slicer couldn't be unpacked. ForgeControl tries again as it starts. "
                  + "If the Slicer tab stays empty, check that this drive has 1 GB free and run this setup again.";
            Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true });
            if (!slicer) { CancelButton.Content = "Close"; CancelButton.IsEnabled = true; return; }   // stay, so it can be read
            await Task.Delay(800);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = (_uninstall ? "ForgeControl couldn't be removed: " : "ForgeControl couldn't be installed: ") + PlainError.Text(ex);
            GoButton.IsEnabled = CancelButton.IsEnabled = true;
        }
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    // Deleting everything includes the settings.
    void RemoveWork_Checked(object sender, RoutedEventArgs e) => RemoveSettingsBox.IsChecked = true;
    void RemoveSettings_Unchecked(object sender, RoutedEventArgs e) => RemoveWorkBox.IsChecked = false;
}
