using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Save a finished print to the Gallery: a new numbered project, or a reprint of an existing one.</summary>
public partial class SaveProjectWindow : Window
{
    static readonly Dictionary<string, SaveProjectWindow> OpenWindows = new();

    readonly PrinterViewModel _printer;
    readonly StagedJob _job;
    readonly string _root;
    readonly ObservableCollection<string> _models = new();
    string? _savedFolder;
    bool _busy;

    public static void Open(Window owner, PrinterViewModel printer, StagedJob job, string projectsRoot)
    {
        if (OpenWindows.TryGetValue(job.Folder, out var w)) { w.Activate(); return; }
        w = new SaveProjectWindow(printer, job, projectsRoot) { Owner = owner };
        OpenWindows[job.Folder] = w;
        w.Closed += (_, _) => OpenWindows.Remove(job.Folder);
        w.Show();
    }

    SaveProjectWindow(PrinterViewModel printer, StagedJob job, string root)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _printer = printer;
        _job = job;
        _root = root;

        if (File.Exists(job.CoverPath))
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;   // don't keep the file locked
            img.UriSource = new Uri(job.CoverPath);
            img.EndInit();
            Cover.Source = img;
        }

        NameBox.Text = job.DisplayName;
        // Ready to type over: most of the time you'll want your own short name.
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
        var i = job.Info;
        var took = TimeSpan.FromSeconds(i.PrintSeconds);
        Details.Text = $"{i.Printer} · {(i.Ended ?? i.Started):ddd MMM d, h:mm tt} · {(took.TotalHours >= 1 ? $"{(int)took.TotalHours}h {took.Minutes:00}m" : $"{took.Minutes}m")}"
                     + (i.Slicer.Length > 0 ? $"\n{i.Slicer}" + (i.LayerHeight > 0 ? $" · {i.LayerHeight:0.##} mm layers" : "") : "");
        FilamentList.ItemsSource = i.Filaments.Select(f => new
        {
            Brush = (Brush?)(f.Color.Length >= 7 ? new BrushConverter().ConvertFromString(f.Color[..7]) as Brush : null) ?? Brushes.Gray,
            Text = $"T{f.Tool}  {f.Label}  ·  {f.WeightG:0.#} g",
        }).ToList();
        ModelList.ItemsSource = _models;

        // Same gcode already saved? Then it's most likely a reprint.
        var projects = ProjectStore.List(root);
        ProjectBox.ItemsSource = projects;
        var match = ProjectStore.FindByGcode(root, i.File, i.GcodeSize);
        if (match != null)
        {
            ProjectBox.SelectedItem = projects.First(p => p.Folder == match.Folder);
            ReprintRadio.IsChecked = true;
        }
        else if (projects.Count > 0) ProjectBox.SelectedIndex = 0;
        if (projects.Count == 0) ReprintPanel.Visibility = Visibility.Collapsed;

        // The source .3mf, from beside the gcode or the slicer's recent projects.
        if (SourceModels.Find(job.DisplayName) is { } src) _models.Add(src);

        UpdatePreview();
    }

    bool Reprint => ReprintRadio.IsChecked == true && ProjectBox.SelectedItem is ProjectInfo;
    bool AsPlate => PlateRadio.IsChecked == true && ProjectBox.SelectedItem is ProjectInfo;

    void UpdatePreview()
    {
        if (!IsInitialized) return;
        var existing = Reprint || AsPlate;
        NameBox.IsEnabled = !existing;
        ModelPanel.Visibility = existing ? Visibility.Collapsed : Visibility.Visible;
        var target = (ProjectBox.SelectedItem as ProjectInfo)?.FolderName;
        FolderPreview.Text = Reprint ? $"Adds this print to the history in {target}"
            : AsPlate ? $"Adds it to {target} as plate {((ProjectInfo)ProjectBox.SelectedItem!).Plates.Count + 1}"
            : $"Folder: {ProjectStore.FolderName(ProjectStore.NextNumber(_root), NameBox.Text.Length > 0 ? NameBox.Text : "Untitled")}";
        SaveButton.Content = Reprint ? "Add reprint" : AsPlate ? "Add plate" : "Save";
    }

    void Name_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdatePreview();
    void Mode_Changed(object sender, RoutedEventArgs e) => UpdatePreview();
    void Project_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (IsInitialized && ProjectBox.SelectedItem != null && PlateRadio.IsChecked != true) ReprintRadio.IsChecked = true;
        UpdatePreview();
    }

    void AddModel_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add model files",
            Multiselect = true,
            Filter = "3D models (*.3mf;*.stl;*.step;*.stp;*.obj;*.scad)|*.3mf;*.stl;*.step;*.stp;*.obj;*.scad|All files|*.*",
        };
        if (dlg.ShowDialog(this) == true)
            foreach (var f in dlg.FileNames)
                if (!_models.Contains(f)) _models.Add(f);
    }

    void RemoveModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string f }) _models.Remove(f);
    }

    void Status(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error ? Colors2.Red : (Brush)FindResource("TextFillColorSecondaryBrush");
    }

    void SetBusy(bool busy)
    {
        _busy = busy;
        SaveButton.IsEnabled = DiscardButton.IsEnabled = LaterButton.IsEnabled = !busy;
    }

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_savedFolder != null) { Close(); return; }
        var name = NameBox.Text.Trim();
        if (!Reprint && ProjectStore.SafeName(name).Length == 0) { Status("Give it a name.", true); return; }

        SetBusy(true);
        try
        {
            if (!File.Exists(_job.GcodePath) || !_job.Info.GcodeComplete)
            {
                Status("Copying the gcode from the printer…");
                if (!await Staging.EnsureGcodeAsync(_job))
                    throw new IOException($"couldn't get the gcode from {_job.Info.Printer}. Is it online?");
            }
            Status("Saving…");
            var notes = NotesBox.Text;
            if (Reprint)
            {
                var p = ProjectStore.Load(((ProjectInfo)ProjectBox.SelectedItem!).Folder) ?? (ProjectInfo)ProjectBox.SelectedItem!;
                var plate = Math.Max(0, ProjectStore.PlateIndexOf(p, _job.Info.File, _job.Info.GcodeSize));
                await Task.Run(() => ProjectStore.AddReprint(p, _job, notes, plate));
                _savedFolder = p.Folder;
                Status($"Added to {p.FolderName}. It now has {p.History.Count} prints.");
            }
            else if (AsPlate)
            {
                var p = ProjectStore.Load(((ProjectInfo)ProjectBox.SelectedItem!).Folder) ?? (ProjectInfo)ProjectBox.SelectedItem!;
                var index = await Task.Run(() => ProjectStore.AddPlateFromJob(p, _job, notes));
                _savedFolder = p.Folder;
                Status($"Added to {p.FolderName} as plate {index + 1}.");
            }
            else
            {
                var models = _models.ToList();
                var p = await Task.Run(() => ProjectStore.SaveNew(_root, _job, name, notes, models));
                _savedFolder = p.Folder;
                Status($"Saved as {p.FolderName}.");
            }
            _printer.PendingHandled(_job);
            // Saved: nothing more to do here.
            _busy = false;
            Close();
        }
        catch (Exception ex)
        {
            Status("Couldn't save: " + PlainError.Text(ex), true);
            SetBusy(false);
        }
    }

    void Discard_Click(object sender, RoutedEventArgs e)
    {
        var r = Ask.Show(this, $"Don't keep \"{_job.DisplayName}\"?\n\nIts staged copy on this PC is deleted.",
            "Don't save", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;
        _printer.PendingHandled(_job);
        Close();
    }

    void Later_Click(object sender, RoutedEventArgs e) => Close();

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_savedFolder != null) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_savedFolder}\"") { UseShellExecute = true });
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_busy && _savedFolder == null) e.Cancel = true;   // don't close mid-copy
        base.OnClosing(e);
    }
}
