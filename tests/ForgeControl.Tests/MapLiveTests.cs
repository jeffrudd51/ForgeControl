using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// Real places from the real map servers, drawn into the folder FORGECONTROL_MAP_LIVE (skipped without it), and sliced
/// too when FORGECONTROL_MAP_SLICE is set, with the slicer's variables of <see cref="NewMakersLiveTests"/>.
/// </summary>
public class MapLiveTests
{

    static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

    static async Task Slice(string name, List<GeneratedPart> parts, int filaments, Action<string>? join, string work)
    {
        if (Env("FORGECONTROL_MAP_SLICE") is not { } which || which != "all" && !which.Split(',').Contains(name)) return;
        var print = await Generators.SliceAsync("Live " + name, parts, Env("FORGECONTROL_CONVERT_MACHINE")!, Env("FORGECONTROL_CONVERT_PROCESS")!,
            Enumerable.Repeat(Env("FORGECONTROL_CONVERT_FILAMENT")!, filaments).ToList(), Enumerable.Range(0, filaments).ToList(), 4, null, null, CancellationToken.None,
            workRoot: work, afterJoin: join);
        var tools = File.ReadLines(print.Gcode).Where(l => l.Length == 2 && l[0] == 'T').ToList();
        File.AppendAllText(Path.Combine(work, name + ".txt"), $"sliced: {print.Minutes / 60:0.0} h, {print.Grams} g, {tools.Count} tool changes, tools {string.Join(" ", tools.Distinct().Order())}{print.LeftOutNote}\n{print.Gcode}\n");
        Assert.Empty(print.LeftOut);
        Assert.Equal(filaments, tools.Distinct().Count());
    }

    [Theory]
    [InlineData("chicago", "41.8875,-87.6230,1200", MapModel.Shape.Square, 5)]
    [InlineData("halfdome", "37.7458,-119.5335,8000", MapModel.Shape.Hexagon, 0)]
    [InlineData("notredame", "41.6984,-86.2338,320", MapModel.Shape.Square, 5)]
    [InlineData("monterey", "36.6090,-121.8940,1600", MapModel.Shape.Round, 0)]
    public async Task A_real_place(string name, string at, MapModel.Shape shape, double border)
    {
        if (Env("FORGECONTROL_MAP_LIVE") is not { } folder) return;
        var v = at.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var map = await MapModel.FetchAsync(new(name, v[0], v[1], v[2], v[2]), null, CancellationToken.None);
        var made = MapModel.Make(map, new(150, shape, MapModel.HillsFor(map), Border: border, Words: border > 0 ? name.ToUpperInvariant() : "", Magnet: border > 0 ? 6 : 0, MagnetDeep: 2.2));
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), ModelPreview.Render(made.Parts.Select(p => (p.Mesh, MapModelTests.Ideal(p.Role), 0.0)).ToList()));
        // Four spools: the plate and the streets, the name and the buildings and the snow on the light one.
        int Spool(MapModel.Role r) => r switch { MapModel.Role.Streets or MapModel.Role.Frame => 2, MapModel.Role.Water => 3, MapModel.Role.Green => 4, _ => 1 };
        var used = made.Parts.Select(p => Spool(p.Role)).Distinct().Order().ToList();
        await Slice(name, MapModel.ToPrint(made, r => r.ToString(), r => used.IndexOf(Spool(r)) + 1), used.Count, null, folder);
    }

    /// <summary>The Map window itself, off the screen: a place found, then its model. Pictures into FORGECONTROL_MAP_WINDOW.</summary>
    [Fact]
    public void The_window_finds_a_place_and_makes_it()
    {
        if (Env("FORGECONTROL_MAP_WINDOW") is not { } folder) return;
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() =>
        {
            try
            {
                var window = new ForgeControl.Views.GeneratorWindow(ForgeControl.Views.GeneratorKind.Map)
                    { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, Width = 1180, Height = 820 };
                window.Show();
                void Wait(Func<bool> until, double most)
                {
                    var clock = Stopwatch.StartNew();
                    while (!until() && clock.Elapsed.TotalSeconds < most)
                    {
                        var frame = new System.Windows.Threading.DispatcherFrame();
                        _ = Task.Delay(100).ContinueWith(_ => frame.Continue = false);
                        System.Windows.Threading.Dispatcher.PushFrame(frame);
                    }
                }
                void Shot(string name)
                {
                    var content = (System.Windows.FrameworkElement)window.Content;
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1180, 820, 96, 96, PixelFormats.Pbgra32);
                    var back = new DrawingVisual();
                    using (var d = back.RenderOpen()) d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new System.Windows.Rect(0, 0, 1180, 820));
                    bmp.Render(back);
                    bmp.Render(content);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using var s = File.Create(Path.Combine(folder, name + ".png"));
                    enc.Save(s);
                }
                var maker = typeof(ForgeControl.Views.GeneratorWindow).GetField("_maker", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                T Of<T>(string f) => (T)maker.GetType().GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(maker)!;
                Wait(() => false, 3);
                Shot("window-1-start");
                Of<System.Windows.Controls.TextBox>("_place").Text = "Mount Rainier";
                Of<System.Windows.Controls.Button>("_find").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Wait(() => Of<ForgeControl.Views.Makers.MapPicker>("_picker").Frame != null, 15);
                Wait(() => false, 4);
                Shot("window-2-frame");
                Of<System.Windows.Controls.Button>("_get").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Wait(() => maker.GetType().GetField("_map", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(maker) != null, 60);
                Wait(() => false, 9);
                Shot("window-3-model");
                Assert.Null(((ForgeControl.Views.Makers.Maker)maker).Missing);
                window.Close();
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }
}
