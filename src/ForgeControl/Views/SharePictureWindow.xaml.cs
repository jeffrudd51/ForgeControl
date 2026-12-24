using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// Share picture (Job 22): one 1080 × 1350 PNG of a print — its photo (the printer's picture of the finished print) or
/// the model's picture when there's none — with what's ticked. Copy or Save; nothing is uploaded.
/// </summary>
public partial class SharePictureWindow : Window
{
    readonly ProjectInfo _project;
    readonly int _plate;
    readonly SharePrint _info;
    readonly byte[]? _photo;
    byte[]? _png;

    public static void Open(Window owner, ProjectInfo project, int plate, byte[]? photo, byte[]? modelPicture = null)
    {
        var info = SharePicture.InfoFor(project, plate);
        if ((info.ModelPicture == null || info.ModelPicture.Length == 0) && modelPicture is { Length: > 0 })
            info = info with { ModelPicture = modelPicture };
        new SharePictureWindow(project, plate, info, photo) { Owner = owner }.ShowDialog();
    }

    /// <summary>The print's photo: the printer's last picture before the bed was lowered, for the printer that made it; null when there's none.</summary>
    public static byte[]? PhotoOf(ProjectInfo project, int plate)
    {
        var last = project.History.Where(h => h.Plate == plate).OrderByDescending(h => h.Date).FirstOrDefault();
        if (last == null) return null;
        var printer = (Application.Current as App)?.Printers.FirstOrDefault(x => x.Name == App.Settings.CurrentPrinterName(last.Printer));
        return printer?.FinishPicture?.Bytes;
    }

    SharePictureWindow(ProjectInfo project, int plate, SharePrint info, byte[]? photo)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _project = project;
        _plate = plate;
        _info = info;
        _photo = photo;
        SourceNote.Text = photo != null ? "Picture: the printer's photo of the finished print."
            : info.ModelPicture is { Length: > 0 } ? "Picture: the model's picture (there's no photo of the print)."
            : "Picture: none (no photo of the print and no model picture).";
        Redraw();
    }

    ShareTicks Ticks() => new(NameTick.IsChecked == true, PrinterTick.IsChecked == true, PrintTimeTick.IsChecked == true,
                               FilamentTick.IsChecked == true, ColoursTick.IsChecked == true);

    void Redraw()
    {
        try
        {
            _png = SharePicture.Render(_info, _photo, Ticks());
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(_png);
            img.EndInit();
            img.Freeze();
            Preview.Source = img;
            StatusText.Text = "";
        }
        catch (Exception ex) { StatusText.Text = "Couldn't draw it: " + PlainError.Text(ex); }
    }

    void Tick_Changed(object sender, RoutedEventArgs e) => Redraw();

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_png == null || Preview.Source is not BitmapSource img) return;
        try
        {
            Clipboard.SetImage(img);
            StatusText.Text = "Copied. Paste it into a chat or a post.";
        }
        catch (Exception ex) { StatusText.Text = "Couldn't copy it: " + PlainError.Text(ex); }
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_png == null) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save share picture",
            FileName = SharePicture.FileName(_project, _plate),
            Filter = "PNG picture (*.png)|*.png",
            DefaultExt = ".png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllBytes(dlg.FileName, _png);
            StatusText.Text = $"Saved {Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex) { StatusText.Text = "Couldn't save it: " + PlainError.Text(ex); }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
