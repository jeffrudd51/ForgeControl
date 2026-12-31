using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

[Collection("color card")]
public class ToolheadAlignTests
{
    /// <summary>The middles of a part's comb lines along one axis, for toolhead <paramref name="t"/>'s row or column.</summary>
    static List<double> Teeth(IReadOnlyList<GeneratedPart> parts, int filament, int t, bool side)
    {
        // A row (or column) is found by the tested toolhead's own lines; T0's are those across the small gap from them.
        (double A0, double A1, double V0, double V1)[] Lines(int f) => parts[f].Mesh.Faces.Chunk(12)
            .Select(b => (X0: b.Min(p => p.Min(v => v.X)), X1: b.Max(p => p.Max(v => v.X)), Y0: b.Min(p => p.Min(v => v.Y)), Y1: b.Max(p => p.Max(v => v.Y)), Z0: b.Min(p => p.Min(v => v.Z))))
            .Where(b => b.Z0 == 0).Select(b => side ? ((double)b.X0, (double)b.X1, (double)b.Y0, (double)b.Y1) : (b.Y0, b.Y1, b.X0, b.X1))
            .Where(b => Math.Abs(b.Item2 - b.Item1 - 0.9) < 0.01 && Math.Abs(b.Item4 - b.Item3 - 6) < 0.01).ToArray();
        var mine = Lines(t);
        var from = mine.GroupBy(l => Math.Round(l.V0, 2)).Single(g => g.Count() == ToolheadAlign.Lines).Key;
        return Lines(filament).Where(l => filament == t ? Math.Abs(l.V0 - from) < 0.01 : Math.Abs(l.V1 - (from - 0.15)) < 0.01).Select(l => (l.A0 + l.A1) / 2).Order().ToList();
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(-0.35)]
    [InlineData(0)]
    [InlineData(0.5)]
    public void The_line_that_meets_gives_the_shift_that_puts_the_toolhead_right(double off)
    {
        var parts = ToolheadAlign.Make(3);
        for (var t = 1; t <= 3; t++)
        foreach (var side in new[] { true, false })
        {
            var t0 = Teeth(parts, 0, t, side);
            var mine = Teeth(parts, t, t, side);
            Assert.Equal(ToolheadAlign.Lines, t0.Count);
            Assert.Equal(ToolheadAlign.Lines, mine.Count);
            var meets = Enumerable.Range(1, ToolheadAlign.Lines).MinBy(n => Math.Abs(mine[n - 1] + off - t0[n - 1]));
            Assert.Equal(-off, ToolheadAlign.Shift(meets), 3);
        }
    }

    static ToolheadAlign.Kept Kept(params double[][] shifts) => new("P", shifts, null, DateTime.UtcNow);

    [Fact]
    public void Each_toolheads_moves_are_shifted_and_the_start_and_end_code_are_not()
    {
        string[] file =
        [
            "T0", "G1 X185 Y1 E15", ";LAYER_CHANGE", "G1 X100 Y100", "G1 X110 E1 ; note X5",
            "T1", "M109 S215 T1", "G1 Y120 F30000", "G1 X120.5 Y121 E.5", "G2 X130 Y131 I1.5 J2 E1", "G91", "G1 X5 Y5", "G90", "G1 Z3", "G1 X0.5 Y131",
            "T0", "G1 X50", "G1 Y60 E1", "; EXECUTABLE_BLOCK_END", "G1 X10 Y10",
        ];
        var moved = 0;
        var got = ToolheadAlign.Rewrite(file, Kept([0, 0], [0.15, -0.2]), n => moved = n).ToList();
        Assert.Equal(
        [
            "T0", "G1 X185 Y1 E15", ";LAYER_CHANGE", "G1 X100 Y100", "G1 X110 E1 ; note X5",
            // The new toolhead's first move is front to back only: side to side it has to go to its own place too.
            "T1", "M109 S215 T1", "G1 Y119.8 F30000 X110.15 ", "G1 X120.65 Y120.8 E.5", "G2 X130.15 Y130.8 I1.5 J2 E1", "G91", "G1 X5 Y5", "G90", "G1 Z3", "G1 X0.5 Y130.8",
            "T0", "G1 X50 Y131 ", "G1 Y60 E1", "; EXECUTABLE_BLOCK_END", "G1 X10 Y10",
            "; ForgeControl: toolheads lined up: T1 +0.15 / -0.20 mm",
        ], got);
        Assert.Equal(5, moved);
    }

    [Fact]
    public void A_second_print_adds_to_the_first_and_the_newer_pc_wins()
    {
        var was = ToolheadAlign.FilePath;
        var dir = Directory.CreateTempSubdirectory("align").FullName;
        double[][] own = [[0, 0], [-0.1, 0.2]], other = [[0, 0], [-0.1, 0.3]];
        try
        {
            ToolheadAlign.FilePath = Path.Combine(dir, "a.json");
            Assert.Null(ToolheadAlign.For("P"));
            ToolheadAlign.Add("P", new Dictionary<int, (double, double)> { [1] = (0.15, -0.2), [3] = (0.05, 0) }, own);
            var now = ToolheadAlign.Add("P", new Dictionary<int, (double, double)> { [1] = (-0.05, 0) }, own);
            Assert.Equal([0.1, -0.2], now.Shifts[1]);
            Assert.Equal([0.05, 0], now.Shifts[3]);
            var mine = ToolheadAlign.Share();

            // Calibrated by the printer itself in between: only the new reading counts.
            Assert.Equal([0.05, 0.05], ToolheadAlign.Add("P", new Dictionary<int, (double, double)> { [1] = (0.05, 0.05) }, other).Shifts[1]);
            Assert.Throws<InvalidOperationException>(() => { for (var i = 0; i < 4; i++) ToolheadAlign.Add("P", new Dictionary<int, (double, double)> { [1] = (0.5, 0) }, other); });

            ToolheadAlign.FilePath = Path.Combine(dir, "b.json");
            ToolheadAlign.Merge(mine);
            Assert.Equal([0.1, -0.2], ToolheadAlign.For("P")!.Shifts[1]);
            Assert.Null(ToolheadAlign.For("Q"));
            ToolheadAlign.Clear("P");
            Assert.Null(ToolheadAlign.For("P"));
            ToolheadAlign.Merge(mine);   // the older one doesn't come back
            Assert.Null(ToolheadAlign.For("P"));
        }
        finally { ToolheadAlign.FilePath = was; Directory.Delete(dir, true); }
    }

    /// <summary>ALIGN_FOLDER=folder: shifts each *.gcode in it into a copy (.lined) and draws the print.</summary>
    [Fact]
    public void Shift_real_files()
    {
        if (Environment.GetEnvironmentVariable("ALIGN_FOLDER") is not { Length: > 0 } folder) return;
        foreach (var f in Directory.GetFiles(folder, "*.gcode"))
            File.WriteAllLines(f + ".lined", ToolheadAlign.Rewrite(File.ReadLines(f), Kept([0, 0], [0.15, -0.2], [-0.05, 0.1], [0, 0.35])));
        System.Windows.Media.Color C(byte r, byte g, byte b) => System.Windows.Media.Color.FromRgb(r, g, b);
        File.WriteAllBytes(Path.Combine(folder, "alignment.png"), TextMesh.OnSta(() => ForgeControl.Views.Makers.ToolheadAlignMaker.Picture(ToolheadAlign.Make(3), [C(255, 255, 255), C(0, 163, 224), C(197, 46, 121), C(255, 241, 63)], [0, 1, 2, 3])));
    }

    [Fact]
    public void A_file_without_layers_it_knows_stays_as_it_is()
    {
        var f = Path.Combine(Directory.CreateTempSubdirectory("align").FullName, "x.gcode");
        File.WriteAllLines(f, ["T1", "G1 X10 Y10"]);
        try { Assert.Null(ToolheadAlign.WriteCopy(f, Kept([0, 0], [0.1, 0]))); }
        finally { Directory.Delete(Path.GetDirectoryName(f)!, true); }
    }
}
