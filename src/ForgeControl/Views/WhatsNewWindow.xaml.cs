using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// What's new: the release notes since the version you last saw, shown once after an update (the first time the main
/// window is on screen), and any time from ⚙ Settings → Startup &amp; updates → What's new.
/// </summary>
public partial class WhatsNewWindow : Window
{
    static WhatsNewWindow? _open;

    /// <summary>After an update: the releases since the last one shown here. A fresh install starts from its own version.</summary>
    public static void ShowIfUpdated(Window owner, bool firstRun)
    {
        var current = ReleaseNotes.Current;
        var s = App.Settings;
        // Before 0.9.48 nothing was recorded: those PCs last saw 0.9.47.
        var last = AppVersion.TryParse(s.LastSeenVersion, out var v) ? v : firstRun ? current : AppVersion.Parse("0.9.47");
        if (s.LastSeenVersion != current.ToString()) { s.LastSeenVersion = current.ToString(); s.Save(); }
        if (current <= last) return;
        if (!ReleaseNotes.Between(last, current).Any()) return;
        Open(owner, last, $"ForgeControl {current.Display}  ·  updated from {last.Display}");
    }

    /// <summary>Settings → What's new: the latest releases, nothing marked new.</summary>
    public static void ShowRecent(Window owner) =>
        Open(owner, ReleaseNotes.Current, $"ForgeControl {ReleaseNotes.Current.Display}  ·  the latest updates");

    /// <summary>How many releases the window lists.</summary>
    const int Shown = 10;

    /// <summary>The latest releases, newest first; the ones after <paramref name="lastSeen"/> are tagged New.</summary>
    static void Open(Window owner, AppVersion lastSeen, string subtitle)
    {
        _open?.Close();
        _open = new WhatsNewWindow(ReleaseNotes.Latest(Shown), lastSeen, subtitle) { Owner = owner };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    WhatsNewWindow(List<Release> releases, AppVersion lastSeen, string subtitle)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        SubTitle.Text = subtitle;
        bool divided = false, anyNew = releases.Any(r => r.Version > lastSeen);
        foreach (var r in releases)
        {
            bool isNew = r.Version > lastSeen;
            if (!isNew && anyNew && !divided)
            {
                var earlier = new TextBlock { Text = "Earlier releases", Style = (Style)FindResource("Caption"), Margin = new Thickness(4, 8, 0, 10) };
                Releases.Children.Add(earlier);
                divided = true;
            }
            Releases.Children.Add(Card(r, isNew));
        }
    }

    Border Card(Release r, bool isNew)
    {
        var panel = new StackPanel();
        var head = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        head.Inlines.Add(new Run(r.Version.Display));
        if (r.Title.Length > 0)
        {
            var t = new Run("  " + Capital(r.Title)) { FontWeight = FontWeights.Normal };
            t.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
            head.Inlines.Add(t);
        }
        if (isNew)
        {
            var tag = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            tag.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            var label = new TextBlock { Text = "New", FontSize = 12, FontWeight = FontWeights.SemiBold };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
            tag.Child = label;
            DockPanel.SetDock(tag, Dock.Right);
            var headRow = new DockPanel();
            headRow.Children.Add(tag);
            headRow.Children.Add(head);
            panel.Children.Add(headRow);
        }
        else panel.Children.Add(head);
        foreach (var point in r.Points)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(2, 8, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentFillColorDefaultBrush");
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
            AddMarkdown(text.Inlines, point);
            row.Children.Add(text);
            panel.Children.Add(row);
        }
        return new Border { Style = (Style)FindResource("Card"), Child = panel };
    }

    static string Capital(string s) => s.Length > 0 ? char.ToUpper(s[0]) + s[1..] : s;

    /// <summary>The release notes' little markdown: **bold** and `code`.</summary>
    static void AddMarkdown(InlineCollection inlines, string text)
    {
        foreach (Match m in Regex.Matches(text, @"\*\*(.+?)\*\*|`([^`]+)`|[^*`]+|[*`]"))
        {
            if (m.Groups[1].Success) inlines.Add(new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold });
            else if (m.Groups[2].Success)
            {
                var code = new Run(m.Groups[2].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas") };
                code.SetResourceReference(TextElement.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                inlines.Add(code);
            }
            else inlines.Add(new Run(m.Value));
        }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();

    void Help_Click(object sender, RoutedEventArgs e)
    {
        Close();
        ((App)Application.Current).OpenHelp();
    }
}
