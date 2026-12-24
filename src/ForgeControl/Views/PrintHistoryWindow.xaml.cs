using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// The project's finished prints (or one plate's): each with 1 to 5 stars and a short note. The rating is kept in the
/// project's own file (project.json), so it's in the backup and reaches the other PCs; on a client the server saves it.
/// </summary>
public partial class PrintHistoryWindow : Window
{
    readonly ProjectInfo _project;
    readonly int? _plate;
    readonly string? _remote;
    static readonly Brush Gold = (Brush)new BrushConverter().ConvertFrom("#FFF2A900")!;

    public static void Open(Window owner, ProjectInfo project, int? plate, string? remote) =>
        new PrintHistoryWindow(project, plate, remote) { Owner = owner }.ShowDialog();

    PrintHistoryWindow(ProjectInfo project, int? plate, string? remote)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _project = project;
        _plate = plate;
        _remote = remote;
        Title = plate is { } pi && pi >= 0 && pi < project.Plates.Count
            ? $"Prints · {project.Title} · {project.PlateLabel(pi)}" : $"Prints · {project.Title}";
        Fill();
    }

    void Fill()
    {
        Rows.Children.Clear();
        var entries = _project.History.Where(h => _plate == null || h.Plate == _plate).OrderByDescending(h => h.Date).ToList();
        if (entries.Count == 0)
        {
            Rows.Children.Add(new TextBlock
            {
                Text = "No finished prints yet. Once a print finishes, rate it here.",
                TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Caption"),
            });
            return;
        }
        foreach (var h in entries)
        {
            var entry = h;
            var head = new TextBlock
            {
                FontWeight = FontWeights.SemiBold,
                Text = $"{h.Date:ddd MMM d, yyyy HH:mm} · {(_project.Plates.Count > 1 && h.Plate >= 0 ? _project.PlateLabel(h.Plate) + " · " : "")}{App.Settings.CurrentPrinterName(h.Printer)}",
            };
            var detailText = string.Join(" · ", new[]
            {
                h.PrintSeconds > 0 ? SharePicture.Duration(h.PrintSeconds) : null,
                h.FilamentMm > 0 ? $"{h.FilamentMm * 0.00298:0} g" : null,
            }.Where(s => s != null));
            var detail = new TextBlock { Text = detailText, Style = (Style)FindResource("Caption"), Margin = new Thickness(0, 2, 0, 6) };
            detail.Visibility = detailText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            var stars = new StackPanel { Orientation = Orientation.Horizontal };
            for (var n = 1; n <= 5; n++)
            {
                var star = n;
                var b = new Button
                {
                    Content = (h.Rating ?? 0) >= n ? "★" : "☆",
                    Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 4, 0),
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    FontSize = 19, Foreground = Gold, Cursor = Cursors.Hand,
                    ToolTip = $"{(h.Rating == star ? "Click to clear the rating" : $"{star} star{(star == 1 ? "" : "s")}")}",
                };
                System.Windows.Automation.AutomationProperties.SetName(b, $"{star} star{(star == 1 ? "" : "s")}");
                b.Click += async (_, _) => await SaveAsync(entry, entry.Rating == star ? null : star, entry.RatingNote ?? "");
                stars.Children.Add(b);
            }
            var clear = new Button
            {
                Content = "Clear", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0),
                Visibility = h.Rating != null ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = "Remove the stars and the note",
            };
            clear.Click += async (_, _) => await SaveAsync(entry, null, "");
            stars.Children.Add(clear);

            var note = new TextBox
            {
                Text = h.RatingNote ?? "", MaxLength = 160, Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "A short note about this print (kept with its stars)",
                IsEnabled = h.Rating != null,
            };
            System.Windows.Automation.AutomationProperties.SetName(note, "Note about this print");
            note.LostFocus += async (_, _) =>
            {
                if (entry.Rating != null && (entry.RatingNote ?? "") != note.Text.Trim())
                    await SaveAsync(entry, entry.Rating, note.Text);
            };
            note.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter && entry.Rating != null) { e.Handled = true; await SaveAsync(entry, entry.Rating, note.Text); }
            };

            Rows.Children.Add(new Border
            {
                Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(12), CornerRadius = new CornerRadius(6),
                Background = (Brush)FindResource("CardBackgroundFillColorDefaultBrush"),
                BorderBrush = (Brush)FindResource("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
                Child = new StackPanel { Children = { head, detail, stars, note } },
            });
        }
    }

    async Task SaveAsync(HistoryEntry h, int? stars, string note)
    {
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        try
        {
            if (_remote != null) await HubClient.RateAsync(_remote, h, stars, text);
            else await Task.Run(() => ProjectStore.SetRating(_project, h, stars, text));
            h.Rating = stars;
            h.RatingNote = stars == null ? null : text;
            StatusText.Text = stars == null ? "Rating cleared." : $"Saved: {stars} star{(stars == 1 ? "" : "s")}{(text != null ? " with a note" : "")}.";
            Fill();
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
        }
        catch (Exception ex) { StatusText.Text = "Couldn't save it: " + PlainError.Text(ex); }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
