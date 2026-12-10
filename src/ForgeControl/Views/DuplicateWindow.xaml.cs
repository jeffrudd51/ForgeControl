using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// Lists Library projects made from the same file (see <see cref="DuplicateFinder"/>). The oldest of each group stays;
/// the others can be deleted one by one, into the Recycle Bin.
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
            Lead.Text = "Couldn't look for copies: " + ex.Message;
        }
        finally { ScanButton.IsEnabled = true; }
    }

    Border BuildGroup(DuplicateGroup group)
    {
        var inner = new StackPanel();
        var keep = group.Projects.OrderBy(p => p.Number).First();
        inner.Children.Add(new TextBlock
        {
            Text = group.Projects.Count + " projects made from " + (group.What.Length > 0 ? group.What : "the same file"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var p in group.Projects.OrderBy(p => p.Number))
            inner.Children.Add(BuildRow(p, p.Number == keep.Number, group));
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

    DockPanel BuildRow(ProjectInfo p, bool isKeeper, DuplicateGroup group)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var prints = p.History.Count;
        var detail = new TextBlock
        {
            Text = $"#{p.Number}  {p.Title}  ·  {p.Plates.Count} plate{(p.Plates.Count == 1 ? "" : "s")}  ·  " +
                   $"{prints} print{(prints == 1 ? "" : "s")}  ·  made {p.Created:yyyy-MM-dd}" + (isKeeper ? "  ·  kept" : ""),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        row.Children.Add(detail);
        if (isKeeper) return row;

        var delete = new Button { Content = "Delete", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(delete, Dock.Right);
        delete.Click += async (_, _) => await DeleteAsync(p, group);
        row.Children.Add(delete);
        return row;
    }

    async Task DeleteAsync(ProjectInfo p, DuplicateGroup group)
    {
        if (Ask.Show(this, $"Delete #{p.Number} {p.Title}?\n\nIts folder (gcode, pictures, notes and print history) goes to the Recycle Bin, so it can be restored from there.",
                "Delete this copy", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            await Task.Run(() => ProjectStore.Delete(p));
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            App.Notify("Copy deleted", $"#{p.Number} {p.Title} went to the Recycle Bin.");
            await ScanAsync();
        }
        catch (Exception ex)
        {
            Ask.Show(this, ex.Message, "Delete this copy", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
