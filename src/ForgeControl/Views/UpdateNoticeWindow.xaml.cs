using System.Windows;
using System.Windows.Threading;

namespace ForgeControl.Views;

/// <summary>
/// A client PC's heads-up before it updates itself to the server's version: a cheerful line, a countdown, and
/// Update now / Not now. When the countdown runs out it updates.
/// </summary>
public partial class UpdateNoticeWindow : Window
{
    /// <summary>One of these opens the window, picked at random.</summary>
    public static readonly string[] Quips =
    [
        "Good news, everyone!",
        "Hold onto your nozzles!",
        "Fresh out of the oven: a new ForgeControl!",
        "New version just dropped. Mind the stringing.",
        "The printers asked for this one personally.",
        "It's time. The update has chosen you.",
        "Brace yourself: improvements are coming.",
        "Shiny new bits, layer by layer.",
        "Upgrade in progress. No supports needed.",
        "Your ForgeControl is about to level up!",
        "Warming up the update nozzle…",
        "Ding! Your update is ready.",
        "Plot twist: there's a new version.",
        "We fixed things. Probably on purpose.",
        "Now with 100% more new!",
    ];

    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Action _now;
    readonly Action _later;
    int _left;
    bool _decided;

    UpdateNoticeWindow(string version, int seconds, Action now, Action later)
    {
        InitializeComponent();
        _now = now;
        _later = later;
        _left = seconds;
        Quip.Text = Quips[Random.Shared.Next(Quips.Length)];
        Detail.Text = $"The server runs ForgeControl {(Services.AppVersion.TryParse(version, out var v) ? v.Display : version)}, so this PC is updating too. It closes and opens again by itself " +
                      "in a few seconds, and prints keep going.";
        ShowLeft();
        _tick.Tick += (_, _) =>
        {
            if (--_left <= 0) { Decide(_now); return; }
            ShowLeft();
        };
        Loaded += (_, _) => _tick.Start();
        // Closed with the X: the same as Not now.
        Closed += (_, _) => { _tick.Stop(); if (!_decided) { _decided = true; _later(); } };
    }

    /// <summary>Shows the heads-up. <paramref name="now"/> runs on Update now or when the countdown ends; <paramref name="later"/> on Not now.</summary>
    public static void Show(string version, int seconds, Action now, Action later) =>
        new UpdateNoticeWindow(version, seconds, now, later).Show();

    void ShowLeft() => Countdown.Text = $"Updating in {_left} second{(_left == 1 ? "" : "s")}…";

    void Decide(Action a)
    {
        if (_decided) return;
        _decided = true;
        _tick.Stop();
        Close();
        a();
    }

    void Now_Click(object sender, RoutedEventArgs e) => Decide(_now);
    void Later_Click(object sender, RoutedEventArgs e) => Decide(_later);
}
