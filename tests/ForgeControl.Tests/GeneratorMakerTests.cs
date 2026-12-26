using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using ForgeControl.Views.Makers;
using Xunit;
using Xunit.Sdk;

namespace ForgeControl.Tests;

/// <summary>Job 25 part 2: one class per Make something maker, each building its own rows, parts, title and note.</summary>
public class GeneratorMakerTests
{
    /// <summary>What a maker with no photo, model, place or preset yet says, instead of making parts.</summary>
    static string? NeedFirst(GeneratorKind kind) => kind switch
    {
        GeneratorKind.Swatch => "Pick the spool's slicer preset.",
        GeneratorKind.Photo => "Choose a photo first.",
        GeneratorKind.Lithophane => "Choose a photo first.",
        GeneratorKind.Words => "Choose a model first.",
        GeneratorKind.Logo => "Choose a picture first.",
        GeneratorKind.ToolTray => "Choose a photo first.",
        GeneratorKind.QrSign => "Type the network's name.",
        GeneratorKind.City => "Type a place and click Get the map.",
        GeneratorKind.Terrain => "Type a place and click Get the map.",
        GeneratorKind.Painting => "Choose a photo first.",
        GeneratorKind.ColorPhoto or GeneratorKind.ColorLithophane or GeneratorKind.Puzzle => "Choose a photo first.",
        _ => null,
    };

    [Fact]
    public void Every_maker_builds_its_parts_from_its_default_rows()
    {
        Exception? failed = null;
        var madeParts = new List<string>();
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var kind in Enum.GetValues<GeneratorKind>())
                {
                    var host = new FakeHost();
                    var maker = Maker.Create(kind, host);
                    Assert.False(string.IsNullOrWhiteSpace(maker.WindowTitle), $"{kind}: no window title");
                    Assert.False(string.IsNullOrWhiteSpace(maker.Heading), $"{kind}: no heading");
                    Assert.False(string.IsNullOrWhiteSpace(maker.HeaderNote), $"{kind}: no header note");
                    maker.AddRows();
                    maker.ShowPicked();
                    if (kind != GeneratorKind.Swatch) Assert.True(host.Rows > 0, $"{kind}: added no rows");
                    Assert.False(string.IsNullOrWhiteSpace(maker.TitleFor()), $"{kind}: no file title");
                    Assert.False(string.IsNullOrWhiteSpace(maker.MakeNote()), $"{kind}: no note under the picture");
                    if (NeedFirst(kind) is { } sentence)
                    {
                        var ex = Assert.Throws<InvalidOperationException>(maker.Parts);
                        Assert.Equal(sentence, ex.Message);
                        continue;
                    }
                    var parts = maker.Parts();
                    Assert.NotEmpty(parts);
                    Assert.All(parts, p => Assert.True(p.Mesh.Faces.Count > 0, $"{kind}: a part has no faces"));
                    madeParts.Add(kind.ToString());
                }
            }
            catch (Exception e) { failed = e; }
        }) { IsBackground = true, Name = "maker test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(3))) throw new XunitException("The makers did not finish in three minutes.");
        if (failed != null) throw new XunitException("A maker failed with its default rows: " + failed);
        // The makers that need nothing but their defaults made parts: every other kind says what it needs first.
        Assert.Equal(Enum.GetValues<GeneratorKind>().Count(k => NeedFirst(k) == null), madeParts.Count);
    }

    /// <summary>The window's side, with no window: rows are counted, nothing is shown.</summary>
    internal sealed class FakeHost : IMakerHost
    {
        public int Rows { get; private set; }
        public TextBlock Row(string label, FrameworkElement control) { Rows++; return new TextBlock(); }
        public Brush Brush(string key) => Brushes.Black;
        public Style? Caption => null;
        public PrinterViewModel? Printer => null;
        public int? Head => 0;
        public int? SecondHead => null;
        public string? Preset => null;
        public string? Preset2 => null;
        public bool Busy => false;
        public bool Ready => true;
        public void Changed() { }
        public void ShowSecondRows(bool on) { }
        public IReadOnlyList<int> OtherHeads(int? except) => new[] { 0, 1, 2, 3 }.Where(h => h != except).ToList();
        public void SelectSecondHead(int head) { }
        public string? PickFile(string title, string filter) => null;
        public List<Color> PartColors() => new() { Colors.White };
        public void ShowPng(byte[] png, string note) { }
        public string? ShowPhoto(string file, string note) => null;
        public void ShowNoPicture(string note) { }
        public void ShowNote(string text) { }
        public void ShowStatus(string text) { }
        public void SetBusy(bool on) { }
    }
}
