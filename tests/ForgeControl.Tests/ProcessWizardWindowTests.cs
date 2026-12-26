using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The process wizard's window: the filament list and what it says about it. FORGECONTROL_UI_SHOTS (a folder) also saves a picture.</summary>
public class ProcessWizardWindowTests
{
    [Fact]
    public void It_starts_with_any_filament_and_says_what_picking_one_does() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var window = new ProcessWizardWindow();
        var box = Assert.IsType<ComboBox>(window.FindName("FilamentBox"));
        var note = Assert.IsType<TextBlock>(window.FindName("FilamentNote"));
        Assert.Equal("Any filament", box.SelectedItem);
        Assert.Contains("melts slowest", note.Text);
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is { Length: > 0 } shots)
        {
            box.SelectedItem = Environment.GetEnvironmentVariable("FORGECONTROL_WIZARD_FILAMENT") ?? "Any filament";
            var content = (FrameworkElement)window.Content;
            window.Content = null;
            content.Resources.MergedDictionaries.Add(window.Resources);
            var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = content };
            for (var i = 0; i < 2; i++) { host.Measure(new Size(545, 980)); host.Arrange(new Rect(0, 0, 545, 980)); host.UpdateLayout(); }
            var bmp = new RenderTargetBitmap(545, 980, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var s = File.Create(Path.Combine(shots, "process-wizard.png"));
            enc.Save(s);
        }
        window.Close();
    });
}
