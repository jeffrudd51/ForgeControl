using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using ForgeControl.ViewModels;
using Forms = System.Windows.Forms;

namespace ForgeControl.Services;

/// <summary>Notification-area icon: shows every printer's status, opens the window, settings, exit.</summary>
public sealed class TrayIcon : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly Forms.ContextMenuStrip _menu;
    readonly List<Forms.ToolStripItem> _statusItems = new();
    readonly HashSet<PrinterViewModel> _watched = new();

    public event Action? OpenRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public TrayIcon(ObservableCollection<PrinterViewModel> printers)
    {
        _printers = printers;
        var iconStream = Application.GetResourceStream(new Uri("pack://application:,,,/ForgeControl;component/Assets/app.ico"))!.Stream;

        _menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        var open = new Forms.ToolStripMenuItem("Open ForgeControl") { Font = new System.Drawing.Font(_menu.Font, System.Drawing.FontStyle.Bold) };
        open.Click += (_, _) => OpenRequested?.Invoke();
        _menu.Items.Add(open);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        // (printer status lines are inserted here)
        _menu.Items.Add(new Forms.ToolStripSeparator());
        var settings = new Forms.ToolStripMenuItem("Notifications && settings…");
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        _menu.Items.Add(settings);
        var exit = new Forms.ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(exit);
        _menu.Opening += (_, _) => Refresh();

        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize),
            ContextMenuStrip = _menu,
            Text = App.Settings.ProductTitle,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) OpenRequested?.Invoke(); };

        printers.CollectionChanged += OnPrintersChanged;
        OnPrintersChanged(null, null);
    }

    void OnPrintersChanged(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        foreach (var p in _watched.Where(p => !_printers.Contains(p)).ToList()) { p.Changed -= Refresh; _watched.Remove(p); }
        foreach (var p in _printers.Where(p => _watched.Add(p))) p.Changed += Refresh;
        Refresh();
    }

    static string Line(PrinterViewModel p) =>
        p.HasJob ? $"{p.Name}: {p.StatusText} {p.Progress:P0} · {p.TimeLeftText}" : $"{p.Name}: {p.StatusText}";

    void Refresh()
    {
        // Status lines sit between the first two separators.
        if (_statusItems.Count != Math.Max(1, _printers.Count))
        {
            foreach (var i in _statusItems) _menu.Items.Remove(i);
            _statusItems.Clear();
            for (var n = 0; n < Math.Max(1, _printers.Count); n++)
            {
                var item = new Forms.ToolStripMenuItem { Enabled = false };
                _statusItems.Add(item);
                _menu.Items.Insert(2 + n, item);
            }
        }
        if (_printers.Count == 0) _statusItems[0].Text = "No printers yet";
        for (var i = 0; i < _printers.Count; i++) _statusItems[i].Text = Line(_printers[i]).Replace("&", "&&");

        var tip = App.Settings.ProductTitle + "\n" + (_printers.Count == 0 ? "No printers yet"
            : string.Join("\n", _printers.Select(p => p.HasJob ? $"{p.Name}: {p.Progress:P0}" : $"{p.Name}: {p.StatusText}")));
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    /// <summary>One-time hint the first time the window is closed to the tray.</summary>
    public void ShowTip() => _icon.ShowBalloonTip(6000, "Still watching your printers",
        "ForgeControl keeps running here so notifications keep coming. Right-click this icon to exit.",
        Forms.ToolTipIcon.None);

    public void Balloon(string title, string text) => _icon.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _printers.CollectionChanged -= OnPrintersChanged;
        foreach (var p in _watched) p.Changed -= Refresh;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
