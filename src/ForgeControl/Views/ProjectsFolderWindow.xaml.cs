using System.IO;
using System.Windows;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Picks the Library folder: on first run, or from Settings to change it. With a Library already there, an empty or new
/// folder can either take the Library (moved there, see <see cref="LibraryMover"/>) or start a new one.
/// </summary>
public partial class ProjectsFolderWindow : Window
{
    /// <summary>Asks for the folder. Returns the folder chosen (saved in settings), or null for Cancel / Later.</summary>
    public static string? Ask(Window? owner)
    {
        var w = new ProjectsFolderWindow();
        if (owner is { IsVisible: true }) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return w.ShowDialog() == true ? App.Settings.ProjectsFolder : null;
    }

    /// <summary>The Library now, when there is one.</summary>
    readonly string? _current;
    readonly int _currentCount;
    bool _moving;

    ProjectsFolderWindow()
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        var current = App.Settings.ProjectsFolder;
        if (!string.IsNullOrEmpty(current) && Directory.Exists(current))
        {
            _current = current;
            _currentCount = ProjectStore.List(current).Count;
            Title = "Change the Library folder";
            Heading.Text = "Change the Library folder";
            Lead.Text = "Choose a new location for your Library. ForgeControl can move your existing projects there for you.";
            CurrentText.Text = $"Your Library is in {current} ({_currentCount} project{(_currentCount == 1 ? "" : "s")}).";
            CurrentText.Visibility = Visibility.Visible;
        }
        else LaterButton.Content = "Later";
        PathBox.Text = current ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ForgeControl", "Projects");
        Closing += (_, e) => e.Cancel = _moving;   // not while the Library is being moved
    }

    static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    void Path_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) => Refresh();
    void Choice_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) Refresh(); }

    void Refresh()
    {
        var p = PathBox.Text.Trim();
        var valid = p.Length > 0 && Path.IsPathFullyQualified(p);
        Choices.Visibility = Visibility.Collapsed;
        UseButton.Content = "Use this folder";
        if (!valid) { UseButton.IsEnabled = false; Hint.Text = "Enter a full folder path, or choose one with Browse."; return; }

        var count = Directory.Exists(p) ? ProjectStore.List(p).Count : 0;
        UseButton.IsEnabled = true;
        if (_current == null)
        {
            Hint.Text = Directory.Exists(p) ? $"{count} saved projects in this folder." : "This folder will be created.";
            return;
        }
        if (SamePath(p, _current)) { UseButton.IsEnabled = false; Hint.Text = "This is where your Library is now."; return; }
        if (count > 0)
        {
            Hint.Text = $"This folder already has {count} saved project{(count == 1 ? "" : "s")}. ForgeControl will switch to them; your current Library stays where it is.";
            return;
        }

        // An empty or new folder: move the Library there, or start a new one.
        Hint.Text = Directory.Exists(p) ? "" : "This folder will be created.";
        Choices.Visibility = Visibility.Visible;
        var problem = LibraryMover.Problem(_current, p);
        MoveRadio.IsEnabled = problem == null;
        if (problem != null && MoveRadio.IsChecked == true) SwitchRadio.IsChecked = true;
        var otherDrive = !string.Equals(Path.GetPathRoot(Path.GetFullPath(p)), Path.GetPathRoot(Path.GetFullPath(_current)), StringComparison.OrdinalIgnoreCase);
        MoveDetail.Text = problem ?? $"Your {_currentCount} project{(_currentCount == 1 ? "" : "s")}, the slicer presets and the queue move to this folder." +
            (otherDrive ? " It's on another drive, so everything is copied and checked first; then the old folder goes to the Recycle Bin." : "");
        if (MoveRadio.IsChecked == true && MoveRadio.IsEnabled) UseButton.Content = "Move Library";
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Library folder" };
        var p = PathBox.Text.Trim();
        var start = Directory.Exists(p) ? p : Path.GetDirectoryName(p);
        while (!string.IsNullOrEmpty(start) && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
        if (!string.IsNullOrEmpty(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) == true) PathBox.Text = dlg.FolderName;
    }

    async void Use_Click(object sender, RoutedEventArgs e)
    {
        var p = PathBox.Text.Trim();
        var move = _current != null && Choices.Visibility == Visibility.Visible && MoveRadio.IsChecked == true && MoveRadio.IsEnabled;
        if (move)
        {
            // Checked again now (a plate may have been queued since the window opened).
            if (LibraryMover.Problem(_current!, p) is { } problem) { Show(problem, error: true); return; }
            SetBusy(true);
            try
            {
                ProjectWindow.CloseAll();
                var progress = new Progress<string>(s => Show(s));
                await Task.Run(() => LibraryMover.Move(_current!, p, progress));
            }
            catch (Exception ex)
            {
                SetBusy(false);
                Show("The Library couldn't be moved: " + PlainError.Text(ex), error: true);
                return;
            }
            SetBusy(false);
        }
        else
        {
            try { Directory.CreateDirectory(p); }
            catch (Exception ex) { Hint.Text = "Can't use that folder: " + PlainError.Text(ex); return; }
        }
        App.Settings.ProjectsFolder = p;
        App.Settings.Save();
        (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
        DialogResult = true;
    }

    void SetBusy(bool busy)
    {
        _moving = busy;
        UseButton.IsEnabled = LaterButton.IsEnabled = BrowseButton.IsEnabled = PathBox.IsEnabled = Choices.IsEnabled = !busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    void Show(string text, bool error = false)
    {
        ProgressText.Text = text;
        ProgressText.Visibility = Visibility.Visible;
        if (error) ProgressText.Foreground = Colors2.Red;
        else ProgressText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
    }

    void Later_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
