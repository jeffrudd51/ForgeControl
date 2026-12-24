using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Client: save a print that finished (staged on the server) to the server's Gallery.</summary>
public partial class RemoteSaveWindow : Window
{
    static readonly Dictionary<string, RemoteSaveWindow> OpenWindows = new();
    readonly PendingJob _job;
    bool _busy;

    sealed record ProjectItem(string Folder, string Label);

    static string ServerName => App.Settings.HubName ?? "the server";

    public static void Open(Window owner, PrinterViewModel printer, PendingJob job)
    {
        if (OpenWindows.TryGetValue(job.Id, out var w)) { w.Activate(); return; }
        w = new RemoteSaveWindow(job) { Owner = owner };
        OpenWindows[job.Id] = w;
        w.Closed += (_, _) => OpenWindows.Remove(job.Id);
        w.Show();
    }

    RemoteSaveWindow(PendingJob job)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _job = job;
        Heading.Text = job.Name;
        NameBox.Text = job.Name;
        var took = TimeSpan.FromSeconds(job.PrintSeconds);
        Details.Text = $"{job.Printer} · {(job.Ended ?? job.Started):ddd MMM d, h:mm tt} · {(took.TotalHours >= 1 ? $"{(int)took.TotalHours}h {took.Minutes:00}m" : $"{took.Minutes}m")}"
                     + (job.Slicer.Length > 0 ? $"\n{job.Slicer}" + (job.LayerHeight > 0 ? $" · {job.LayerHeight:0.##} mm layers" : "") : "")
                     + $"\nSaved on {ServerName}.";
        FilamentList.ItemsSource = job.Filaments.Select(f => new
        {
            Brush = (Brush?)Colors2.FromHex(f.Color) ?? Brushes.Gray,
            Text = $"T{f.Tool}  {f.Label}  ·  {f.WeightG:0.#} g",
        }).ToList();
        Loaded += async (_, _) => { NameBox.Focus(); NameBox.SelectAll(); await LoadAsync(); };
        Mode_Click(this, new RoutedEventArgs());
    }

    async Task LoadAsync()
    {
        try
        {
            if (_job.HasCover && await HubClient.PendingCoverAsync(_job.Id) is { } bytes)
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(bytes);
                img.EndInit();
                Cover.Source = img;
            }
            var projects = await HubClient.ProjectsAsync();
            var items = projects.OrderByDescending(p => p.Project.Number)
                .Select(p => new ProjectItem(p.Folder, $"#{p.Project.Number}  {p.Project.Name}")).ToList();
            ProjectBox.ItemsSource = items;
            var match = items.FirstOrDefault(i => i.Folder == _job.ReprintOf);
            ProjectBox.SelectedItem = match ?? items.FirstOrDefault();
            if (match != null) ReprintRadio.IsChecked = true;
            if (items.Count == 0) ReprintRadio.IsEnabled = PlateRadio.IsEnabled = false;
            Mode_Click(this, new RoutedEventArgs());
        }
        catch (Exception e) { Status($"Couldn't reach {ServerName}: {PlainError.Text(e)}", true); }
    }

    string Mode => ReprintRadio.IsChecked == true ? "reprint" : PlateRadio.IsChecked == true ? "plate" : "new";

    void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        NameBox.IsEnabled = Mode == "new";
        ProjectBox.IsEnabled = Mode != "new";
        SaveButton.Content = Mode == "reprint" ? "Add reprint" : Mode == "plate" ? "Add plate" : "Save";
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
        var mode = Mode;
        var project = (ProjectBox.SelectedItem as ProjectItem)?.Folder;
        if (mode == "new" && NameBox.Text.Trim().Length == 0) { Status("Give it a name.", true); return; }
        if (mode != "new" && project == null) { Status("Pick the project.", true); return; }
        SetBusy(true);
        Status($"Saving on {ServerName}…");
        try
        {
            var r = await HubClient.SavePendingAsync(_job.Id, new SaveRequest(mode, NameBox.Text.Trim(), NotesBox.Text, project));
            Status(r.Message);
            App.SyncPendingSoon();
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            await Task.Delay(1200);
            _busy = false;
            Close();
        }
        catch (Exception ex) { Status(PlainError.Text(ex), true); SetBusy(false); }
    }

    async void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (Ask.Show(this, $"Don't keep \"{_job.Name}\"?", "Don't save", MessageBoxButton.YesNo, MessageBoxImage.Question,
                            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        SetBusy(true);
        try { await HubClient.DiscardPendingAsync(_job.Id); }
        catch (Exception ex) { Status(PlainError.Text(ex), true); SetBusy(false); return; }
        App.SyncPendingSoon();
        _busy = false;
        Close();
    }

    void Later_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_busy) e.Cancel = true;
        base.OnClosing(e);
    }
}
