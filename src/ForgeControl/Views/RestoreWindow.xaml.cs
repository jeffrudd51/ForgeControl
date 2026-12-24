using System.ComponentModel;
using System.IO;
using System.Windows;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>A row in the backup tree: a project, or one of its plates.</summary>
public sealed class RestoreItem : INotifyPropertyChanged
{
    public string Name { get; set; } = "";
    /// <summary>The project's folder inside the backup (project rows only).</summary>
    public string Folder { get; set; } = "";
    /// <summary>The plate's place in its project (plate rows only); -1 for a project row.</summary>
    public int Index { get; set; } = -1;
    public List<RestoreItem> Children { get; } = new();

    bool _on = true;
    public bool IsOn
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOn)));
            foreach (var c in Children) c.IsOn = value;   // a project tick takes its plates with it
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>One choice in "Add the plates to": a Library project, or a new one.</summary>
public sealed record TargetChoice(string Folder, string Label);

/// <summary>
/// Puts a backup back: everything, some projects, or single plates into a project you pick. The Library is copied
/// first (to the backup folder), so a restore can be undone.
/// </summary>
public partial class RestoreWindow : Window
{
    readonly AppSettings _settings;
    bool _busy;

    public static void Open(Window owner, AppSettings settings)
    {
        var w = new RestoreWindow(settings);
        if (owner.IsVisible) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.ShowDialog();
    }

    RestoreWindow(AppSettings settings)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _settings = settings;
        Closing += (_, e) => e.Cancel = _busy;
        ShowBackups(settings.BackupFolder);
    }

    string LibraryRoot => _settings.ProjectsFolder ?? "";
    string BackupFolder => _settings.BackupFolder is { Length: > 0 } f ? f : LibraryBackup.DefaultFolder();

    void ShowBackups(string? folder)
    {
        var list = LibraryBackup.List(folder is { Length: > 0 } f ? f : LibraryBackup.DefaultFolder());
        BackupBox.ItemsSource = list;
        BackupBox.SelectedIndex = list.Count > 0 ? 0 : -1;
        if (list.Count == 0)
        {
            StatusText.Text = $"No backups in {BackupFolder}. Make one from Settings, or pick the folder they are in.";
            RestoreButton.IsEnabled = false;
        }
        RefreshTree();
    }

    void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Backup folder" };
        if (Directory.Exists(BackupFolder)) dlg.InitialDirectory = BackupFolder;
        if (dlg.ShowDialog(this) != true) return;
        _settings.BackupFolder = dlg.FolderName;
        _settings.Save();
        ShowBackups(dlg.FolderName);
    }

    void Backup_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => RefreshTree();

    void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (Tree == null || TargetRow == null) return;   // still being built
        RefreshTree();
    }

    BackupInfo? Chosen => BackupBox.SelectedItem as BackupInfo;

    void RefreshTree()
    {
        if (Tree == null || TargetRow == null) return;
        var backup = Chosen;
        var broken = backup == null ? null : ChainProblem(backup);
        TargetRow.Visibility = PlatesRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var nodes = new List<RestoreItem>();
        if (backup != null)
        {
            foreach (var p in backup.Projects)
            {
                var node = new RestoreItem { Name = $"{p.Name}  ({p.Plates.Count} plate{(p.Plates.Count == 1 ? "" : "s")})", Folder = p.Folder };
                for (var i = 0; i < p.Plates.Count; i++)
                    node.Children.Add(new RestoreItem { Name = string.IsNullOrWhiteSpace(p.Plates[i]) ? $"Plate {i + 1}" : p.Plates[i], Index = i });
                nodes.Add(node);
            }
        }
        Tree.ItemsSource = nodes;
        Tree.IsEnabled = backup != null && broken == null && AllRadio.IsChecked != true;

        if (PlatesRadio.IsChecked == true) ShowTargets();
        RestoreButton.IsEnabled = !_busy && backup != null && broken == null;
        if (broken != null) StatusText.Text = broken;
        else if (backup != null && StatusText.Text.StartsWith("No backups"))
            StatusText.Text = "";

        // Everything: the ticks don't matter, so show them all on.
        if (AllRadio.IsChecked == true) foreach (var n in nodes) n.IsOn = true;
    }

    void ShowTargets()
    {
        var list = new List<TargetChoice> { new("", "New project (one for each backup project)") };
        if (LibraryRoot is { Length: > 0 } root && Directory.Exists(root))
            foreach (var p in ProjectStore.List(root))
                list.Add(new TargetChoice(p.Folder, $"#{p.Number}  {p.Title}"));
        var keep = (TargetBox.SelectedItem as TargetChoice)?.Folder;
        TargetBox.ItemsSource = list;
        TargetBox.SelectedIndex = Math.Max(0, list.FindIndex(t => t.Folder == keep));
        TargetBox.IsEnabled = LibraryRoot is { Length: > 0 };
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Chosen is not { } backup) return;
        if (LibraryRoot is not { Length: > 0 } root || !Directory.Exists(root))
        {
            StatusText.Text = "Choose a Library folder first (Settings, Printers & Library).";
            return;
        }
        var everything = AllRadio.IsChecked == true;
        var projects = (Tree.ItemsSource as List<RestoreItem> ?? new())
            .Where(n => everything || (ProjectsRadio.IsChecked == true && n.IsOn))
            .Select(n => n.Folder).ToList();
        var plates = (Tree.ItemsSource as List<RestoreItem> ?? new())
            .Where(n => PlatesRadio.IsChecked == true)
            .Select(n => (Project: n, Indexes: n.Children.Where(c => c.IsOn).Select(c => c.Index).ToList()))
            .Where(x => x.Indexes.Count > 0).ToList();

        if (!everything && ProjectsRadio.IsChecked == true && projects.Count == 0) { StatusText.Text = "Tick at least one project."; return; }
        if (PlatesRadio.IsChecked == true && plates.Count == 0) { StatusText.Text = "Tick at least one plate."; return; }

        var target = PlatesRadio.IsChecked == true ? (TargetBox.SelectedItem as TargetChoice)?.Folder : null;
        SetBusy(true);
        try
        {
            var progress = new Progress<string>(s => StatusText.Text = s);
            var safety = await Task.Run(() => SafeCopy(root, progress));
            if (PlatesRadio.IsChecked == true)
            {
                await Task.Run(() =>
                {
                    foreach (var (node, indexes) in plates)
                        LibraryBackup.RestorePlates(backup.File, root, node.Folder, indexes, target);
                });
                StatusText.Text = $"Restored {plates.Sum(x => x.Indexes.Count)} plate(s)." + (safety == null ? "" : $" The Library before restoring is in {safety.Name}.");
            }
            else
            {
                var made = await Task.Run(() => LibraryBackup.Restore(backup.File, root, projects, progress));
                StatusText.Text = $"Restored {made.Count} project{(made.Count == 1 ? "" : "s")}." + (safety == null ? "" : $" The Library before restoring is in {safety.Name}.");
            }
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            App.Notify("Restored from a backup", StatusText.Text);
        }
        catch (Exception ex)
        {
            StatusText.Text = "The restore failed: " + PlainError.Text(ex);
        }
        finally { SetBusy(false); }
    }

    /// <summary>The Library as it is now, so the restore can be undone. Null when it is empty.</summary>
    BackupInfo? SafeCopy(string root, IProgress<string> progress)
    {
        // An empty Library is the only reason to skip the copy: nothing could be lost.
        if (!Directory.Exists(root) || !Directory.EnumerateDirectories(root).Any()) return null;
        progress.Report("Copying the Library first…");
        try { return LibraryBackup.Make(root, BackupFolder, "Before restoring"); }
        catch (Exception e)
        {
            throw new InvalidOperationException(
                $"the copy of the Library before restoring failed ({PlainError.Text(e)}), so nothing was changed", e);
        }
    }

    /// <summary>Why this backup can't be restored, or null when its full backup and changes are all there.</summary>
    static string? ChainProblem(BackupInfo backup)
    {
        try { LibraryBackup.Chain(backup); return null; }
        catch (Exception e) { return "This backup can't be restored: " + PlainError.Text(e); }
    }

    void SetBusy(bool busy)
    {
        _busy = busy;
        RestoreButton.IsEnabled = CancelButton.IsEnabled = BackupBox.IsEnabled = FolderButton.IsEnabled = !busy;
        AllRadio.IsEnabled = ProjectsRadio.IsEnabled = PlatesRadio.IsEnabled = !busy;
        Tree.IsEnabled = !busy && Chosen != null && AllRadio.IsChecked != true;
        TargetBox.IsEnabled = !busy && PlatesRadio.IsChecked == true;
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
