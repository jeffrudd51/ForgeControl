using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Prints without a window and says how it goes in one line: above the slicer (Print there). What's in the way gets one button: Add to queue, or Print anyway.
/// </summary>
public partial class QuickPrintBar : UserControl
{
    string _hint = "";
    Func<Task>? _action;

    public QuickPrintBar()
    {
        InitializeComponent();
        Reset();
    }

    /// <summary>What it says when nothing is going on; without one it isn't shown then.</summary>
    public string Hint { get => _hint; set { _hint = value; if (!Busy) Reset(); } }

    /// <summary>A print is being sent.</summary>
    public bool Busy { get; private set; }

    public void Reset()
    {
        Say(_hint);
        Visibility = _hint.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        CloseButton.Visibility = Visibility.Collapsed;
    }

    public void Say(string text, bool error = false, double? progress = null, string? button = null, Func<Task>? action = null)
    {
        Line.Text = text;
        if (error) Line.Foreground = Colors2.Red;
        else Line.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Progress.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
        if (progress is { } v) Progress.Value = v;
        _action = action;
        ActionButton.Content = button;
        ActionButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
        CloseButton.Visibility = progress is null ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;
    }

    async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_action is not { } go || Busy) return;
        _action = null;
        await go();
    }

    void Close_Click(object sender, RoutedEventArgs e) { if (!Busy) Reset(); }

    /// <summary>
    /// Starts it, or says what's in the way. <paramref name="print"/> sends it, <paramref name="queue"/> puts it in the
    /// printer's queue and returns how many wait there. True when it started.
    /// </summary>
    public async Task<bool> SendAsync(QuickVerdict v, string what, Func<IProgress<string>, IProgress<double>, Task> print, Func<Task<int>> queue)
    {
        if (Busy) return false;
        if (v.Printer is not { } p || v.Stop == QuickStop.Problem)
        {
            Log.Info($"Print: {what} not started: {v.Text}");
            Say($"{v.Text} {what} is in the Library.", error: true);
            return false;
        }
        async Task Queue()
        {
            try
            {
                var waiting = await queue();
                Say($"{what} waits for {p.Name} ({waiting} waiting). Clear the bed, then Start next on its card.");
            }
            catch (Exception ex) { Say($"Couldn't add it to {p.Name}'s queue: {PlainError.Text(ex)}", error: true); }
        }
        if (v.Stop == QuickStop.Busy)
        {
            Log.Info($"Print: {what} not started: {v.Text}");
            Say($"{v.Text} {what} is ready in the Library.", button: "Add to queue", action: Queue);
            return false;
        }
        if (v.Stop == QuickStop.Filament)
        {
            Log.Info($"Print: {what} not started: {v.Text}");
            Say($"Not started. {v.Text}", error: true, button: "Print anyway",
                action: () => SendAsync(v with { Stop = QuickStop.None }, what, print, queue));
            return false;
        }

        Busy = true;
        var sending = $"Sending {what} to {p.Name}…";
        Say(sending, progress: 0);
        try
        {
            await print(new Progress<string>(s => { if (Busy) Say(s, progress: Progress.Value); }),
                        new Progress<double>(x => { if (Busy) Say(sending, progress: x); }));
            Busy = false;
            Log.Info($"Print: {what} started on {p.Name} with no questions{(v.Text.Length > 0 ? $" ({v.Text})" : "")}");
            Say($"Printing {what} on {p.Name} (started {DateTime.Now:h:mm tt}). {v.Text}".TrimEnd());
            if (Application.Current.MainWindow is MainWindow main) { main.ShowPrinters(); main.ScrollTo(p.Name); }
            return true;
        }
        catch (Exception ex)
        {
            Busy = false;
            Log.Warn($"Print: {what} didn't start on {p.Name}", ex);
            Say($"It didn't start on {p.Name}: {PlainError.Text(ex)}", error: true, button: "Add to queue", action: Queue);
            return false;
        }
        finally { Busy = false; }
    }
}
