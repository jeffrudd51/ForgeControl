using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The wizard's fit step, built for real: Save waits for good readings and a bridge. FORGECONTROL_UI_SHOTS also saves a picture.</summary>
public class FitStepUiTests
{
    [Fact]
    public void Save_waits_for_five_good_readings_and_a_bridge() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var pane = new CalibrationWizardPane();
        pane.Prepare(new CalibrationJob
        {
            Kind = CalibrationKind.Fit, Printer = "Test", Filament = "Biqu PLA Go", Printed = DateTime.Now, Bridges = FitTest.Bridges.ToList(),
        });
        T Named<T>(string n) where T : class => Assert.IsAssignableFrom<T>(pane.FindName(n));
        var boxes = Named<Grid>("FitGrid").Children.OfType<TextBox>().ToList();
        var save = Named<Button>("MainButton");
        var note = Named<TextBlock>("Note");
        Assert.Equal(Visibility.Visible, Named<StackPanel>("FitBox").Visibility);
        Assert.Equal(5, boxes.Count);
        Assert.Equal(9, Named<StackPanel>("ChoiceList").Children.Count);
        foreach (var (b, t) in boxes.Zip(new[] { "30.10", "30.08", "7.82", "11,80", "30.36" })) b.Text = t;
        Assert.False(save.IsEnabled);   // no bridge yet
        ((RadioButton)Named<StackPanel>("ChoiceList").Children[4]).IsChecked = true;
        Assert.True(save.IsEnabled);
        Assert.Contains("35 mm/s with 90% flow", note.Text.Replace('\u00a0', ' '));
        boxes[2].Text = "3";
        Assert.False(save.IsEnabled);
        Assert.Contains("small hole", note.Text);
        boxes[2].Text = "7.82";
        Assert.True(save.IsEnabled);
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is { Length: > 0 } shots)
        {
            var body = Named<StackPanel>("Body");
            ((ContentControl)body.Parent).Content = null;
            body.Resources.MergedDictionaries.Add(pane.Resources);
            var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = body };
            TextElementColor(host);
            for (var i = 0; i < 2; i++) { host.Measure(new Size(440, 1900)); host.Arrange(new Rect(0, 0, 440, 1900)); host.UpdateLayout(); }
            var bmp = new RenderTargetBitmap(440, 1900, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var s = File.Create(Path.Combine(shots, "fit-step.png"));
            enc.Save(s);
        }
    });

    [Fact]
    public void The_printer_page_offers_the_printed_alignment_test_on_its_step_only() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var pane = new CalibrationWizardPane();
        pane.Prepare(printerMode: true);
        var test = Assert.IsType<Button>(pane.FindName("AlignButton"));
        Assert.Equal(Visibility.Collapsed, test.Visibility);
        typeof(CalibrationWizardPane).GetMethod("ShowPrinterStep", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(pane, [Enum.ToObject(typeof(CalibrationWizardPane).GetNestedType("PrinterStep", System.Reflection.BindingFlags.NonPublic)!, 1)]);
        Assert.Equal(Visibility.Visible, test.Visibility);
        Assert.Contains("plate", Assert.IsType<TextBlock>(pane.FindName("StepText")).Text);
    });

    static void TextElementColor(DependencyObject o) => System.Windows.Documents.TextElement.SetForeground(o, Brushes.White);
}
