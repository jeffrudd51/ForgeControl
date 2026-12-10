using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The first-layer test: one 150 mm sheet, and the looks it is read by.</summary>
public class ZLadderTests
{
    [Fact]
    public void The_sheet_is_one_layer_150_mm_square()
    {
        var file = Path.Combine(Path.GetTempPath(), $"sheet_{Guid.NewGuid():N}.stl");
        try
        {
            ZLadder.Model().WriteStl(file);
            Assert.True(new FileInfo(file).Length > 0);
        }
        finally { File.Delete(file); }
        Assert.Equal(150, ZLadder.Side);
        Assert.Equal(0.2, ZLadder.Height);
    }

    [Fact]
    public void Looks_run_from_too_high_to_too_low_with_one_keep()
    {
        var changes = ZLadder.Looks.Select(l => l.Change).ToList();
        Assert.Equal(changes.OrderBy(c => c), changes);
        Assert.Single(changes, c => c == 0);
        Assert.True(changes[0] < 0 && changes[^1] > 0);
    }

    [Fact]
    public void Mesh_summary_reads_corners_against_the_middle()
    {
        var rows = new List<List<double>>
        {
            new() { 0.10, 0.00, -0.20 },
            new() { 0.05, 0.00, -0.05 },
            new() { 0.00, 0.00, 0.00 },
        };
        var s = ZLadder.MeshSummary(rows);
        Assert.Contains("front-right −0.20", s);
        Assert.Contains("front-left +0.10", s);
        Assert.Contains("0.30 mm from lowest to highest", s);
    }
}
