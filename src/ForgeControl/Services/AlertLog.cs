using System.IO;
using System.Text.Json;
using System.Windows;

namespace ForgeControl.Services;

/// <summary>One alert as it was shown (its card closes by itself; this stays).</summary>
public sealed record LoggedAlert(DateTime At, string Printer, AlertKind Kind, string Title, string Body, string? Snapshot);

/// <summary>
/// The alerts this PC showed lately (the last 50, up to 3 days), for the bell at the top right: red while some came in
/// that haven't been looked at. Kept across restarts (an update restarts the app).
/// </summary>
public static class AlertLog
{
    static string FilePath => Path.Combine(AppSettings.LocalFolder, "alert-log.json");
    const int Max = 50;

    sealed record Saved(List<LoggedAlert> Items, int Unseen);

    static readonly List<LoggedAlert> _items;
    static int _unseen;

    static AlertLog()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) is { } s)
            {
                _items = s.Items.Where(a => a.At > DateTime.Now.AddDays(-3)).Take(Max).ToList();
                _unseen = Math.Min(s.Unseen, _items.Count);
                return;
            }
        }
        catch (Exception e) { Log.Warn("Alerts: couldn't read the list", e); }
        _items = new();
    }

    /// <summary>Newest first.</summary>
    public static IReadOnlyList<LoggedAlert> Items => _items;
    /// <summary>Alerts that came in since the list was last opened.</summary>
    public static int Unseen => _unseen;
    /// <summary>Raised on the UI thread when the list or the unseen count changes.</summary>
    public static event Action? Changed;
    /// <summary>What clicking an alert does (printer, action): set by the notifier, the same as clicking its card.</summary>
    public static Action<string, string>? Activate { get; set; }

    public static void Add(LoggedAlert a) => OnUi(() =>
    {
        _items.Insert(0, a);
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
        _unseen = Math.Min(_unseen + 1, _items.Count);
        Save();
    });

    public static void MarkSeen() => OnUi(() => { if (_unseen == 0) return; _unseen = 0; Save(); });

    public static void Clear() => OnUi(() => { _items.Clear(); _unseen = 0; Save(); });

    static void OnUi(Action a)
    {
        var d = Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) { a(); Changed?.Invoke(); }
        else d.BeginInvoke(() => { a(); Changed?.Invoke(); });
    }

    static void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(new Saved(_items, _unseen))); }
        catch (Exception e) { Log.Warn("Alerts: couldn't save the list", e); }
    }
}
