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
    static readonly Color[] City = { Color.FromRgb(0xF2, 0xF0, 0xEA), Color.FromRgb(0x38, 0x3C, 0x44), Color.FromRgb(0x2F, 0x7F, 0xD0), Color.FromRgb(0x4C, 0xA0, 0x48) };
    static readonly Color[] Land = { Color.FromRgb(0xA8, 0x8C, 0x6C), Color.FromRgb(0x4C, 0xA0, 0x48), Color.FromRgb(0x2F, 0x7F, 0xD0), Color.FromRgb(0xF6, 0xF6, 0xF4) };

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
    [InlineData("chicago", "41.8875,-87.6230", 1200, 150, false)]
    [InlineData("redcloud", "40.0889,-98.5195", 1000, 150, false)]
    [InlineData("monterey", "36.6090,-121.8940", 1600, 150, true)]
    [InlineData("manhattan220", "40.7050,-74.0130", 1600, 220, false)]
    public async Task A_real_town(string name, string at, double meters, double size, bool round)
    {
        if (Env("FORGECONTROL_MAP_LIVE") is not { } folder) return;
        var clock = Stopwatch.StartNew();
        var area = await CityMap.FetchAsync(at, meters, null, CancellationToken.None);
        var got = clock.Elapsed.TotalSeconds;
        var parts = CityMap.Make(area, new(size, meters, 1, round, name.ToUpperInvariant(), "Segoe UI", false, true));
        var made = clock.Elapsed.TotalSeconds - got;
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview(parts, parts.Select(p => City[new[] { "map", "streets", "water", "green" }.ToList().IndexOf(p.Name)]).ToList()));
        File.WriteAllText(Path.Combine(folder, name + ".txt"), $"{name}: got {got:0.0} s, made {made:0.0} s; {area.Buildings.Count(b => !b.Part)} buildings, {area.Buildings.Count(b => b.Known && !b.Part)} with a height, " +
            $"{area.Buildings.Count(b => b.Part)} parts, {area.Trees.Count} trees, {area.Water.Count} water, {area.Green.Count} green; {string.Join(", ", parts.Select(p => $"{p.Name} {p.Mesh.Triangles}"))}\n");
        await Slice(name, parts, parts.Count, null, folder);
    }

    [Theory]
    [InlineData("halfdome", "37.7458,-119.5335", 8, 150, false, double.NaN)]
    [InlineData("craterlake", "42.9410,-122.1090", 16, 150, true, double.NaN)]
    [InlineData("zermatt", "45.9900,7.7000", 16, 150, false, double.NaN)]
    [InlineData("oahu", "21.4500,-157.9800", 50, 150, false, double.NaN)]
    public async Task Real_land(string name, string at, double km, double size, bool round, double snow)
    {
        if (Env("FORGECONTROL_MAP_LIVE") is not { } folder) return;
        var clock = Stopwatch.StartNew();
        var area = await Terrain.FetchAsync(at, km, null, CancellationToken.None);
        var got = clock.Elapsed.TotalSeconds;
        var spec = new Terrain.Spec(size, km, 1.3, round, name.ToUpperInvariant(), "Segoe UI", Terrain.SecondColor.Land, SnowAbove: snow);
        var parts = Terrain.Make(area, spec);
        var paint = Terrain.Paint(parts[0].Mesh, area, spec, out var used);
        var made = clock.Elapsed.TotalSeconds - got;
        NewMakersTests.Closed(parts[0].Mesh);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.PreviewOf(Terrain.ByFilament(parts[0].Mesh, paint).Select(x => (x.Mesh, Land[(int)used[x.Filament - 1]], 0.0))
            .Concat(parts.Skip(1).Select(p => (p.Mesh, Land[0], 0.0))).ToList()));
        File.WriteAllText(Path.Combine(folder, name + ".txt"), $"{name}: got {got:0.0} s, made {made:0.0} s; {area.Source}; {string.Join(" ", used)}; {string.Join(", ", parts.Select(p => $"{p.Name} {p.Mesh.Triangles}"))}\n");
        await Slice(name, parts, used.Count, f => Slicer3mf.Paint(f, parts[0].Mesh, paint), folder);
    }
}
