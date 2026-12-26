using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ForgeControl.Views;
using Microsoft.Toolkit.Uwp.Notifications;
using Windows.UI.Notifications;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

public enum AlertKind { Finished, Failed, Cancelled, Paused, Problem, Offline, FirstLayer, Test, PlateDone, FirstLayerProblem }

public sealed record PrinterAlert(PrinterViewModel Printer, AlertKind Kind, string Title, string Body);

/// <summary>
/// Windows notifications under the app's own ID (see <see cref="AppIdentity"/>).
/// Clicking one, or its buttons, opens the app on that printer.
/// </summary>
public sealed class Notifier
{
    readonly AppSettings _settings;
    readonly ToastNotifier _toasts;
    // Notifications must stay referenced for their click events to reach us.
    readonly List<ToastNotification> _live = new();

    /// <summary>(printer name or null, action): raised on the UI thread when a notification or its button is clicked.</summary>
    public event Action<string?, string>? Activated;

    public Notifier(AppSettings settings)
    {
        _settings = settings;
        // Earlier builds registered through the toolkit under a path-based ID that Windows won't pop up; remove it.
        try { ToastNotificationManagerCompat.Uninstall(); } catch { }
        _toasts = ToastNotificationManager.CreateToastNotifier(AppIdentity.Aumid);
        AlertLog.Activate = (p, a) => Activated?.Invoke(p, a);
    }

    public bool WindowsAllowsNotifications => _toasts.Setting == NotificationSetting.Enabled;

    bool Enabled(AlertKind kind) => IsOn(_settings.Notifications, kind);

    /// <summary>Is this kind of alert turned on in Settings → Notifications (for this PC's cards and for phone alerts)?</summary>
    public static bool IsOn(NotificationSettings n, AlertKind kind)
    {
        return kind switch
        {
            AlertKind.Finished or AlertKind.PlateDone => n.Finished,
            AlertKind.Failed => n.Failed,
            AlertKind.Cancelled => n.Cancelled,
            AlertKind.Paused => n.Paused,
            AlertKind.Problem => n.Problems,
            AlertKind.Offline => n.Offline,
            AlertKind.FirstLayer => n.FirstLayer,
            AlertKind.FirstLayerProblem => n.CheckFirstLayer,
            _ => true,
        };
    }

    /// <summary>Shows a notification. Silent: only a quiet copy in the notification center (e.g. a print another PC sent).</summary>
    public async Task ShowAsync(PrinterAlert alert, bool silent = false)
    {
        if (!Enabled(alert.Kind)) return;
        var n = _settings.Notifications;

        string? snapshot = null;
        if ((n.Snapshots || alert.Kind is AlertKind.FirstLayer or AlertKind.FirstLayerProblem) && alert.Kind != AlertKind.Offline)
            snapshot = await alert.Printer.SaveSnapshotAsync(finished: alert.Kind is AlertKind.Finished or AlertKind.PlateDone);
        var thumb = alert.Printer.SaveThumbnailFile();
        // Kept for the alerts list at the top right, after the card has closed (not quiet copies of others' prints).
        if (!silent)
        {
            AlertLog.Add(new LoggedAlert(DateTime.Now, alert.Printer.Name, alert.Kind, alert.Title, alert.Body, snapshot ?? thumb));
        }

        var b = new ToastContentBuilder()
            .AddArgument("action", "open")
            .AddArgument("printer", alert.Printer.Name)
            .AddText(alert.Title)
            .AddText(alert.Body)
            .AddAttributionText(alert.Printer.Name);

        // Windows needs escaped file:/// URIs for local pictures (the path has spaces).
        if (snapshot != null) b.AddInlineImage(FileUri(snapshot));
        if (thumb != null) b.AddAppLogoOverride(FileUri(thumb));

        if (alert.Kind == AlertKind.PlateDone)
            b.AddButton(new ToastButton()
                .SetContent("Start next plate")
                .AddArgument("action", "next")
                .AddArgument("printer", alert.Printer.Name));
        else if (alert.Kind == AlertKind.Finished && alert.Printer.HasPending)
            b.AddButton(new ToastButton()
                .SetContent("Save to Library")
                .AddArgument("action", "save")
                .AddArgument("printer", alert.Printer.Name));
        else if (alert.Kind != AlertKind.Offline)
            b.AddButton(new ToastButton()
                .SetContent("Watch camera")
                .AddArgument("action", "camera")
                .AddArgument("printer", alert.Printer.Name));
        b.AddButton(new ToastButton().SetContent("Open").AddArgument("action", "open").AddArgument("printer", alert.Printer.Name));

        var quiet = silent || n.InQuietHours(DateTime.Now);
        var sticky = alert.Kind is AlertKind.Failed or AlertKind.Problem or AlertKind.Paused or AlertKind.Offline or AlertKind.PlateDone or AlertKind.FirstLayerProblem;

        // Normally the app shows its own card (it can show the pictures) and Windows keeps a silent copy in the
        // notification center. If Windows says you're busy (presenting, full-screen, quiet time), leave it to Windows.
        var ownCard = !quiet && UserAcceptsNotifications();
        if (ownCard || quiet) b.AddAudio(new ToastAudio { Silent = true });
        else if (sticky) b.SetToastScenario(ToastScenario.Reminder);

        var toast = new ToastNotification(b.GetToastContent().GetXml())
        {
            Group = Safe(alert.Printer.Name),
            Tag = alert.Kind.ToString(),
            SuppressPopup = quiet || ownCard,
        };
        toast.Activated += (_, e) =>
        {
            var args = ToastArguments.Parse((e as ToastActivatedEventArgs)?.Arguments ?? "");
            args.TryGetValue("printer", out var printer);
            var action = args.TryGetValue("action", out var a) ? a : "open";
            Application.Current?.Dispatcher.BeginInvoke(() => Activated?.Invoke(printer, action));
        };
        toast.Dismissed += (_, _) => Forget(toast);
        toast.Failed += (_, _) => Forget(toast);

        lock (_live)
        {
            _live.Add(toast);
            if (_live.Count > 50) _live.RemoveAt(0);
        }
        try { _toasts.Show(toast); } catch { /* notification center copy is a nice-to-have */ }

        if (ownCard)
        {
            PlaySound("Notification.Default", IntPtr.Zero, SND_ALIAS | SND_ASYNC | SND_NODEFAULT);
            AlertPopup.Show(alert.Printer.Name, alert.Title, alert.Body, snapshot, thumb, sticky,
                primary: alert.Kind switch
                {
                    AlertKind.Offline => ((string, string)?)null,
                    AlertKind.PlateDone => ("Start next plate", "next"),
                    AlertKind.Finished when alert.Printer.HasPending => ("Save to Library", "save"),
                    _ => ("Watch camera", "camera"),
                },
                activate: (p, a) => Activated?.Invoke(p, a));
        }
    }

    /// <summary>False while presenting, running something full-screen, or in Windows quiet time.</summary>
    static bool UserAcceptsNotifications()
    {
        try { return SHQueryUserNotificationState(out var s) != 0 || s is 5 /* accepts */ or 1 /* not present (locked) */; }
        catch { return true; }
    }

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern bool PlaySound(string sound, IntPtr module, uint flags);
    const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_ALIAS = 0x10000;

    void Forget(ToastNotification t)
    {
        // Keep it if it went to the notification center (dismissed by timeout); it can still be clicked there.
        lock (_live) if (_live.Count > 20) _live.Remove(t);
    }

    static Uri FileUri(string path) => new(new Uri(path).AbsoluteUri);

    static string Safe(string s) => new(s.Where(char.IsLetterOrDigit).Take(60).ToArray());

    /// <summary>Old snapshot files are only needed while their notification is on screen.</summary>
    public static void CleanupOldSnapshots()
    {
        try
        {
            var dir = Path.Combine(AppSettings.LocalFolder, "alerts");
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir))
                if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-3)) File.Delete(f);
        }
        catch { }
    }
}
