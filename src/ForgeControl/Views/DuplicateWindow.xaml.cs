using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// Lists Library projects made from the same file (see <see cref="DuplicateFinder"/>). The oldest of each group is the one
/// to keep; a copy can be merged into it, so its prints and plates are not lost, or deleted into the Recycle Bin.
/// </summary>
public partial class DuplicateWindow : Window
{
    readonly AppSettings _settings;

    public static void Open(Window owner, AppSettings settings)
    {
        var w = new DuplicateWindow(settings);
        if (owner.IsVisible) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.ShowDialog();
    }

    DuplicateWindow(AppSettings settings)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _settings = settings;
        Loaded += async (_, _) => await ScanAsync();
    }

    async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    async Task ScanAsync()
    {
        var root = _settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Lead.Text = "There's no Library folder yet.";
            return;
        }
        ScanButton.IsEnabled = false;
        Groups.Children.Clear();
        var progress = new Progress<string>(s => Lead.Text = s);
        try
        {
            var groups = await Task.Run(() => DuplicateFinder.Find(root, progress));
            Groups.Children.Clear();
            if (groups.Count == 0)
            {
                Lead.Text = "No project is a copy of another one. Every project came from its own file.";
                return;
            }
            var copies = groups.Sum(g => g.Projects.Count - 1);
            Lead.Text = $"{groups.Count} group{(groups.Count == 1 ? "" : "s")} of copies: {copies} project{(copies == 1 ? "" : "s")} could go. " +
                        "The oldest of each group is kept.";
            foreach (var g in groups) Groups.Children.Add(BuildGroup(g));
        }
        catch (Exception ex)
        {
            Lead.Text = "Couldn't look for copies: " + PlainError.Text(ex);
        }
        finally { ScanButton.IsEnabled = true; }
    }

    Border BuildGroup(DuplicateGroup group)
    {
        var inner = new StackPanel();
        var keep = group.Projects.OrderBy(p => p.Number).First();   // the suggestion: the oldest
        inner.Children.Add(new TextBlock
        {
            Text = group.Projects.Count + " projects made from " + (group.What.Length > 0 ? group.What : "the same file"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var p in group.Projects.OrderBy(p => p.Number))
            inner.Children.Add(BuildRow(p, keep, group));
        return new Border
        {
            Child = inner,
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 0, 0, 10),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)FindResource("ControlStrokeColorDefaultBrush"),
        };
    }

    DockPanel BuildRow(ProjectInfo p, ProjectInfo keep, DuplicateGroup group)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var isKeeper = p.Number == keep.Number;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);

        var prints = p.History.Count;
        var detail = new TextBlock
        {
            Text = $"#{p.Number}  {p.Title}  ·  {p.Plates.Count} plate{(p.Plates.Count == 1 ? "" : "s")}  ·  " +
                   $"{prints} print{(prints == 1 ? "" : "s")}  ·  made {p.Created:yyyy-MM-dd}" + (isKeeper ? "  ·  kept" : ""),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        row.Children.Add(detail);

        // Merge keeps the prints: they move into the project that is kept, with any plate it hasn't got.
        if (!isKeeper)
        {
            var merge = new Button { Content = $"Merge into #{keep.Number}", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
            merge.Click += async (_, _) => await MergeAsync(p, keep);
            buttons.Children.Add(merge);
        }
        // The last project left in a group is the only copy: it can't be deleted.
        if (group.Projects.Count > 1)
        {
            var delete = new Button { Content = "Delete", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
            delete.Click += async (_, _) => await DeleteAsync(p, keep);
            buttons.Children.Add(delete);
        }
        return row;
    }

    async Task MergeAsync(ProjectInfo copy, ProjectInfo keep)
    {
        var prints = copy.History.Count;
        var text = $"Merge #{copy.Number} {copy.Title} into #{keep.Number} {keep.Title}?\n\n" +
                   (prints > 0 ? $"Its {prints} print{(prints == 1 ? "" : "s")} move to #{keep.Number}, " : "") +
                   $"with any plate #{keep.Number} hasn't got, so nothing is lost. Then its folder goes to the Recycle Bin.";
        if (Ask.Show(this, text, $"Merge into #{keep.Number}", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            var merged = await Task.Run(() => ProjectStore.MergeInto(keep, copy));
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            App.Notify($"Merged into #{merged.Number}", $"The prints and plates of #{copy.Number} {copy.Title} are in #{merged.Number} {merged.Title} now.");
            await ScanAsync();
        }
        catch (Exception ex)
        {
            Ask.Show(this, PlainError.Text(ex), $"Merge into #{keep.Number}", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    async Task DeleteAsync(ProjectInfo p, ProjectInfo keep)
    {
        var text = p.Number == keep.Number
            ? $"Delete #{p.Number} {p.Title}?\n\nIts folder, with its prints, plates and notes, goes to the Recycle Bin and nothing moves to another project. If its prints matter, close this and merge a copy into it instead."
            : $"Delete #{p.Number} {p.Title}?\n\nIts folder, with its prints, plates and notes, goes to the Recycle Bin and nothing moves to #{keep.Number}. Use Merge to keep them.";
        if (Ask.Show(this, text, "Delete this project", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            await Task.Run(() => ProjectStore.Delete(p));
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            App.Notify("Project deleted", $"#{p.Number} {p.Title} went to the Recycle Bin.");
            await ScanAsync();
        }
        catch (Exception ex)
        {
            Ask.Show(this, PlainError.Text(ex), "Delete this project", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
