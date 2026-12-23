using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;
using ForgeControl.Tests;

public class ClaudePanelUiTests
{
    static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    /// <summary>Photos wait above the message box, each with its own X, and show in the message they went with, in a narrow panel too.</summary>
    [Fact]
    public void Photos_show_above_the_box_and_in_the_message()
    {
        var dir = Directory.CreateTempSubdirectory("fc-panel-").FullName;
        Exception? failed = null;
        ClaudePanel? panel = null;
        // A profile of its own: the panel saves its chat, and must never touch the real one.
        var was = Environment.GetEnvironmentVariable("FORGECONTROL_PROFILE");
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", "panel-test");
        PrinterCardUiTests.UiHost.Run(() =>
        {
            Assert.EndsWith("panel-test", AppSettings.LocalFolder);
            try
            {
                var files = new List<string>();
                foreach (var (w, h) in new[] { (1600, 1200), (900, 1600) })
                {
                    var px = new byte[w * h * 4];
                    for (var i = 0; i < px.Length; i += 4) (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(i / 4 % w * 200 / w), 120, (byte)(i / 4 / w * 200 / h), 255);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
                    files.Add(Path.Combine(dir, $"{w}.png"));
                    using var f = File.Create(files[^1]);
                    enc.Save(f);
                }
                panel = new ClaudePanel();
                var items = (ObservableCollection<ChatItem>)typeof(ClaudePanel).GetField("_items", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                var waiting = (ObservableCollection<PhotoItem>)typeof(ClaudePanel).GetField("_photos", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                items.Clear();
                foreach (var f in files)
                    waiting.Add(new PhotoItem(f, BitmapFrame.Create(new Uri(f), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)));
                items.Add(new UserItem("The long side is 63.6 mm. Can you make this cover?", waiting.ToList()));
                items.Add(new UserItem("", [waiting[0]]));
                ((UIElement)panel.FindName("InputArea")).Visibility = Visibility.Visible;
                ((UIElement)panel.FindName("Scroll")).Visibility = Visibility.Visible;
                ((UIElement)panel.FindName("SetupArea")).Visibility = Visibility.Collapsed;
                foreach (var width in new[] { 340.0, 460 })
                {
                    var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = panel };
                    for (var i = 0; i < 2; i++) { host.Measure(new Size(width, 800)); host.Arrange(new Rect(0, 0, width, 800)); host.UpdateLayout(); }
                    Assert.Equal(5, All<Image>(panel).Count(i => i.Source != null && i.ActualWidth > 20));   // 2 + 1 in the chat, 2 waiting
                    var xs = All<Button>(panel).Where(b => b.ToolTip is "Leave this photo out").ToList();
                    Assert.Equal(2, xs.Count);
                    foreach (var b in All<Button>((DependencyObject)panel.FindName("InputArea")).Where(b => b.IsVisible || b.ActualWidth > 0))
                        Assert.InRange(b.TransformToAncestor(host).Transform(new Point(b.ActualWidth, 0)).X, 20, width);
                    Assert.True(((FrameworkElement)panel.FindName("Input")).ActualWidth > 150);
                    if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is { Length: > 0 } shots)
                    {
                        var bmp = new RenderTargetBitmap((int)width, 800, 96, 96, PixelFormats.Pbgra32);
                        bmp.Render(host);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(bmp));
                        using var s = File.Create(Path.Combine(shots, $"claude-{width:0}.png"));
                        enc.Save(s);
                    }
                    host.Child = null;
                }
                // The X takes that photo out.
                var x = All<Button>(panel).First(b => b.ToolTip is "Leave this photo out");
                x.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Single(waiting);
                items.Clear();
            }
            catch (Exception e) { failed = e; }
            finally
            {
                // Its save waits two seconds: stopped, so nothing is written after the test.
                (typeof(ClaudePanel).GetField("_saveTimer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel) as System.Windows.Threading.DispatcherTimer)?.Stop();
            }
        });
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", was);
        Directory.Delete(dir, true);
        Assert.True(failed == null, failed?.ToString());
    }
}
