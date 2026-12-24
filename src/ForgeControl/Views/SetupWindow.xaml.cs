using System.IO;
using System.Windows;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// First run: printers (name + IP) and the Projects folder. From Settings: just the printers.
/// </summary>
public partial class SetupWindow : Window
{
    readonly bool _firstRun;

    /// <summary>The printers chosen (null if cancelled). The Projects folder is saved to settings directly.</summary>
    public List<PrinterConfig>? Printers { get; private set; }

    public static List<PrinterConfig>? FirstRun()
    {
        var w = new SetupWindow(firstRun: true);
        return w.ShowDialog() == true ? w.Printers : null;
    }

    public static List<PrinterConfig>? EditPrinters(Window owner)
    {
        var w = new SetupWindow(firstRun: false) { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        return w.ShowDialog() == true ? w.Printers : null;
    }

    SetupWindow(bool firstRun)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _firstRun = firstRun;
        Editor.Load(App.Settings.Printers);

        if (firstRun)
        {
            FolderBox.Text = App.Settings.ProjectsFolder
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ForgeControl", "Projects");
            CancelButton.Content = "Quit";
        }
        else
        {
            Title = "Printers";
            Heading.Text = "Printers";
            Intro.Text = "Add, rename or remove printers. Use Test to check an address answers. Changes apply as soon as you save.";
            PrintersTitle.Visibility = Visibility.Collapsed;
            FolderSection.Visibility = Visibility.Collapsed;
            DoneButton.Content = "Save";
        }
    }

    void Folder_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var p = FolderBox.Text.Trim();
        FolderHint.Text = p.Length == 0 || !Path.IsPathFullyQualified(p) ? "Enter or browse to a full folder path."
            : Directory.Exists(p) ? $"Found it: {ProjectStore.List(p).Count} saved projects."
            : "This folder doesn't exist yet; it will be created.";
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Projects folder" };
        var start = FolderBox.Text.Trim();
        while (!string.IsNullOrEmpty(start) && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
        if (!string.IsNullOrEmpty(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    void Done_Click(object sender, RoutedEventArgs e)
    {
        var (printers, error) = Editor.Result();
        if (error == null && _firstRun && printers.Count == 0) error = "Add at least one printer.";
        if (error == null && _firstRun)
        {
            var folder = FolderBox.Text.Trim();
            if (folder.Length == 0 || !Path.IsPathFullyQualified(folder)) error = "Choose a Projects folder.";
            else
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    App.Settings.ProjectsFolder = folder;
                }
                catch (Exception ex) { error = "Can't use that Projects folder: " + PlainError.Text(ex); }
            }
        }
        if (error != null) { ErrorText.Text = error; return; }
        Printers = printers;
        DialogResult = true;
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
