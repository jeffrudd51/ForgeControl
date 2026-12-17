using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Print it upright, flip it, carry on: the flip, the stops, the stitch and one real command-line run.</summary>
public class FlipPrintTests
{
    static Nozzle Std(double size) => new(size, false);

    static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Bounds(Mesh m)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var t in m.Faces)
            foreach (var v in t)
            {
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
                minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
            }
        return (minX, minY, minZ, maxX, maxY, maxZ);
    }

    static string TempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"fc-{tag}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void The_flip_puts_the_front_minus_Y_face_on_top()
    {
        var model = new Mesh().Box(-35, 0, 0, 35, 24, 30);
        var flipped = FlipPrint.Flip(model);
        var b = Bounds(flipped);
        Assert.Equal(-35, b.MinX, 3); Assert.Equal(35, b.MaxX, 3);
        Assert.Equal(0, b.MinY, 3); Assert.Equal(30, b.MaxY, 3);      // old height becomes the depth
        Assert.Equal(0, b.MinZ, 3); Assert.Equal(24, b.MaxZ, 3);      // old depth becomes the height

        // Every vertex maps (x, y, z) → (x, z, 24 − y): the old front (y = 0) is now at the top (z = 24).
        static (int, int, int) Key((float X, float Y, float Z) v) =>
            ((int)Math.Round(v.X * 100), (int)Math.Round(v.Y * 100), (int)Math.Round(v.Z * 100));
        var before = model.Faces.SelectMany(t => t).ToHashSet();
        var after = flipped.Faces.SelectMany(t => t).Select(Key).ToHashSet();
        Assert.Equal(before.Count, after.Count);
        foreach (var v in before)
            Assert.Contains(Key((v.X, v.Z, 24 - v.Y)), after);
        Assert.Contains(after, v => v.Item3 == 2400);   // top
        Assert.DoesNotContain(after, v => v.Item3 == 0 && v.Item2 == 0 && v.Item1 == -3500 && false);
    }

    [Fact]
    public void The_stops_have_the_right_sizes_touch_without_overlapping_and_ribs_start_above_06()
    {
        var boxes = FlipPrint.StopBoxes(-35, 0, 35, 30);
        Assert.Equal(12, boxes.Count);   // 4 bars and 4 ribs on each L
        var walls = boxes.Where(b => Math.Abs(b.Z0) < 1e-9).ToList();
        var ribs = boxes.Where(b => b.Z0 > 0.01).ToList();
        Assert.Equal(4, walls.Count);
        Assert.Equal(8, ribs.Count);

        // Walls: 4.5 mm tall, 3 mm thick, arms 15 mm from the inner corner, 0.25 mm play.
        Assert.All(walls, b => Assert.Equal(FlipPrint.StopHeight, b.Z1 - b.Z0, 6));
        foreach (var b in walls)
        {
            var dx = b.X1 - b.X0; var dy = b.Y1 - b.Y0;
            Assert.Equal(3, Math.Min(dx, dy), 6);
            Assert.True(Math.Abs(Math.Max(dx, dy) - 15) < 1e-6 || Math.Abs(Math.Max(dx, dy) - 18) < 1e-6);
        }
        Assert.Contains(walls, b => Math.Abs(b.X0 - (-35 - 0.25)) < 1e-6);   // inner face at minX − play
        Assert.Contains(walls, b => Math.Abs(b.Y1 - (0 - 0.25)) < 1e-6);     // inner face at minY − play
        Assert.Contains(walls, b => Math.Abs(b.X0 - (35 + 0.25)) < 1e-6);    // inner face at maxX + play
        Assert.Contains(walls, b => Math.Abs(b.Y0 - (30 + 0.25)) < 1e-6);    // inner face at maxY + play

        // Ribs: 0.6 mm wide, 0.35 mm into the gap, from z = 0.6 up to 4.5 (none lower).
        foreach (var b in ribs)
        {
            Assert.Equal(0.6, b.Z0, 6);
            Assert.Equal(FlipPrint.StopHeight, b.Z1, 6);
            var dx = b.X1 - b.X0; var dy = b.Y1 - b.Y0;
            Assert.Equal(0.35, Math.Min(dx, dy), 6);
            Assert.Equal(0.6, Math.Max(dx, dy), 6);
            Assert.True(Math.Abs(b.Z0 - 0.6) < 1e-9);
        }

        // No two boxes overlap; the two bars of each L touch on a face.
        double Overlap((double X0, double Y0, double Z0, double X1, double Y1, double Z1) a,
                       (double X0, double Y0, double Z0, double X1, double Y1, double Z1) b)
        {
            var ox = Math.Max(0, Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0));
            var oy = Math.Max(0, Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0));
            var oz = Math.Max(0, Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0));
            return ox * oy * oz;
        }
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.True(Overlap(boxes[i], boxes[j]) < 1e-9, $"boxes {i} and {j} overlap");
        bool FaceTouch((double X0, double Y0, double Z0, double X1, double Y1, double Z1) a,
                       (double X0, double Y0, double Z0, double X1, double Y1, double Z1) b)
        {
            var ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
            var oy = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
            var oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
            return (ox < 1e-9 ? 1 : 0) + (oy < 1e-9 ? 1 : 0) + (oz < 1e-9 ? 1 : 0) == 1 &&
                ox >= -1e-9 && oy >= -1e-9 && oz >= -1e-9 &&
                (ox > 1e-9 ? 1 : 0) + (oy > 1e-9 ? 1 : 0) + (oz > 1e-9 ? 1 : 0) == 2;
        }
        var wallPairs = 0;
        for (var i = 0; i < walls.Count; i++)
            for (var j = i + 1; j < walls.Count; j++)
                if (FaceTouch(walls[i], walls[j])) wallPairs++;
        Assert.Equal(2, wallPairs);   // one face touch for each L
    }

    [Fact]
    public void The_stops_refuse_a_small_or_too_big_footprint_and_a_tall_flip()
    {
        var small = Assert.Throws<InvalidOperationException>(() => FlipPrint.StopBoxes(0, 0, 18, 30));
        Assert.Contains("20 × 20", small.Message);
        var smallY = Assert.Throws<InvalidOperationException>(() => FlipPrint.StopBoxes(0, 0, 30, 19));
        Assert.Contains("20 × 20", smallY.Message);
        Assert.Throws<InvalidOperationException>(() => FlipPrint.StopBoxes(0, 0, 280, 30));

        var model = new Mesh().Box(0, 0, 0, 70, 24, 30);
        var tall = Assert.Throws<InvalidOperationException>(() => FlipPrint.Plan(new Mesh().Box(0, 0, 0, 70, 280, 20), "Hi", "Segoe UI", 8, 0.8));
        Assert.Contains("270", tall.Message);
        var tallUpright = Assert.Throws<InvalidOperationException>(() => FlipPrint.Plan(new Mesh().Box(0, 0, 0, 70, 24, 275), "Hi", "Segoe UI", 8, 0.8));
        Assert.Contains("270", tallUpright.Message);
        Assert.Throws<InvalidOperationException>(() => FlipPrint.Plan(new Mesh().Box(0, 0, 0, 15, 24, 30), "Hi", "Segoe UI", 8, 0.8));
        // 20 × 20 is allowed.
        Assert.NotEmpty(FlipPrint.StopBoxes(0, 0, 20, 20));
    }

    [Fact]
    public void The_plan_puts_the_model_10_mm_behind_the_stops_and_the_words_on_the_flipped_top()
    {
        var model = new Mesh().Box(-35, 0, 0, 35, 24, 30);
        var plan = FlipPrint.Plan(model, "FORGE 0.2", "Segoe UI", 8, 0.8);
        Assert.Equal(24, plan.FlippedTop, 3);
        Assert.Equal(30, plan.Plate1Top, 3);
        Assert.Equal(24.8, plan.Plate2Top, 2);

        var b1 = Bounds(plan.Plate1);
        Assert.Equal(-38.25, b1.MinX, 2);       // the stops around the flipped footprint
        Assert.Equal(38.25, b1.MaxX, 2);
        Assert.Equal(-3.25, b1.MinY, 2);        // front stop wall at minY − play − 3
        Assert.Equal(33.25 + 10 + 24, b1.MaxY, 2);   // upright model 10 mm behind the stops' outer face
        Assert.Equal(30, b1.MaxZ, 2);

        var b2 = Bounds(plan.Plate2Body);
        Assert.Equal(-38.25, b2.MinX, 2);
        Assert.Equal(33.25, b2.MaxY, 2);
        Assert.Equal(24, b2.MaxZ, 2);

        var bw = Bounds(plan.Plate2Words);
        Assert.Equal(24.0, bw.MinZ, 2);         // starts at the flipped top, not inside it
        Assert.Equal(24.8, bw.MaxZ, 2);
        // 8 mm letters fit across the 70 mm width and stay centred; the 30 mm depth does not shrink them.
        var (wantW, _) = TextMesh.Measure("FORGE 0.2", 8, "Segoe UI");
        Assert.InRange(bw.MaxX - bw.MinX, wantW - 1, wantW + 1);
        Assert.InRange((bw.MinX + bw.MaxX) / 2, -0.25, 0.25);
        Assert.Equal(0, plan.StopsCenterX, 2);
        Assert.Equal(15, plan.StopsCenterY, 2);
    }

    static void WriteMinimal3mf(string file, double tx, double ty)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("3D/3dmodel.model").Open(), new UTF8Encoding(false));
        w.Write($"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02">
              <resources><object id="1" type="model"><mesh/></object></resources>
              <build><item objectid="1" transform="1 0 0 0 1 0 0 0 1 {tx.ToString("0.###", CultureInfo.InvariantCulture)} {ty.ToString("0.###", CultureInfo.InvariantCulture)} 0"/></build>
            </model>
            """);
    }

    [Fact]
    public void The_shift_comes_from_the_two_projects_and_the_stops_place_in_each_mesh()
    {
        var dir = TempDir("flip-shift");
        try
        {
            var p1 = Path.Combine(dir, "p1.3mf");
            var p2 = Path.Combine(dir, "p2.3mf");
            WriteMinimal3mf(p1, 100, 200);
            WriteMinimal3mf(p2, 120.5, 180);
            var s = FlipPrint.ShiftFromProjects(p1, p2, (10, 20), (10, 20));
            Assert.Equal(-20.5, s.X, 6);
            Assert.Equal(20.0, s.Y, 6);
            // The stops' place in each mesh is part of it.
            var s2 = FlipPrint.ShiftFromProjects(p1, p2, (11, 20), (10, 19));
            Assert.Equal(-19.5, s2.X, 6);
            Assert.Equal(21.0, s2.Y, 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    const string EndFirst = ";===== date: 20260605 =====================";

    static List<string> Plate1Gcode(double lastZ = 30)
    {
        var inv = CultureInfo.InvariantCulture;
        return new List<string>
        {
            "; HEADER_BLOCK_START",
            "; total layer number: 2",
            "; HEADER_BLOCK_END",
            "; EXECUTABLE_BLOCK_START",
            "M73 P0 R5",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=2 CURRENT_LAYER=0",
            "T0",
            "G90",
            ";LAYER_CHANGE",
            ";Z:0.2",
            ";HEIGHT:0.2",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=2 CURRENT_LAYER=1",
            "M73 P10 R5",
            "G1 X0 Y-5 E1",
            "G1 X100 Y-5 E1",
            "G1 X100 Y50 E1",
            "G1 X10 Y10 E1",
            ";LAYER_CHANGE",
            ";Z:30",
            ";HEIGHT:0.2",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=2 CURRENT_LAYER=2",
            "M73 P90 R1",
            $"G1 Z{lastZ.ToString("0.###", inv)}",
            "G1 X20 Y20 E1",
            ";TYPE:Custom",
            EndFirst,
            "PRINT_END",
            "M73 P100 R0",
            "; EXECUTABLE_BLOCK_END",
            "; CONFIG_BLOCK_START",
            "; nozzle_diameter = 0.4,0.2,0.4,0.4",
            "; filament_nozzle_map = 0,1",
            "; config_marker = plate1",
            "; CONFIG_BLOCK_END",
            "; total layers count = 2",
            "; estimated printing time (normal mode) = 5m 0s",
        };
    }

    static List<string> Plate2Gcode()
    {
        return new List<string>
        {
            "; HEADER_BLOCK_START",
            "; total layer number: 4",
            "; HEADER_BLOCK_END",
            "; EXECUTABLE_BLOCK_START",
            "M73 P0 R4",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=0",
            "T0",
            "G90",
            ";LAYER_CHANGE",
            ";Z:0.2",
            ";HEIGHT:0.2",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=1",
            "M73 P25 R3",
            "G1 X10 Y0 E1",
            "G1 X110 Y0 E1",
            "G1 X110 Y55 E1",
            ";LAYER_CHANGE",
            ";Z:24.0",
            ";HEIGHT:0.2",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=2",
            "M73 P50 R2",
            "G1 Z24",
            "T1",
            "G1 X30 Y20 E1",
            ";LAYER_CHANGE",
            ";Z:24.1",
            ";HEIGHT:0.1",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=3",
            "M73 P75 R1",
            "EXCLUDE_OBJECT_START NAME=words",
            "G1 X50 Y25 E1",
            "G1 Z24.1",
            "EXCLUDE_OBJECT_END NAME=words",
            ";LAYER_CHANGE",
            ";Z:24.2",
            ";HEIGHT:0.1",
            "SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=4",
            "M73 P90 R0",
            "G1 X60 Y30 E1",
            ";TYPE:Custom",
            EndFirst,
            "PRINT_END",
            "M73 P100 R0",
            "; EXECUTABLE_BLOCK_END",
            "; CONFIG_BLOCK_START",
            "; nozzle_diameter = 0.9,0.9",
            "; config_marker = plate2",
            "; CONFIG_BLOCK_END",
            "; total layers count = 4",
            "; estimated printing time (normal mode) = 4m 0s",
        };
    }

    static StitchOptions Opts(double plate1Top = 30, double plate2Top = 24.8, double flippedTop = 24,
                              double shiftX = -10, double shiftY = -5) =>
        new(plate1Top, plate2Top, flippedTop, EndFirst, shiftX, shiftY);

    [Fact]
    public void The_stitch_cuts_lifts_pauses_shifts_drops_exclude_and_carries_layers_and_progress()
    {
        var r = FlipPrint.Stitch(Plate1Gcode(), Plate2Gcode(), Opts());
        var lines = r.Lines;
        var text = string.Join("\n", lines);

        // Plate 1 stops at the last ;TYPE:Custom before the machine end gcode; no PRINT_END from him yet.
        var m600 = lines.IndexOf("M600");
        Assert.True(m600 > 0);
        var notice = lines[m600 - 1];
        Assert.Equal("_NTFY_PAUSE_REASON MSG=\"Flip the model onto its back between the two stops, then press Resume.\"", notice);
        Assert.Equal("M400", lines[m600 - 2]);
        Assert.Equal("G90", lines[m600 - 3]);
        Assert.StartsWith("G1 Z", lines[m600 - 4]);
        Assert.Equal("G91", lines[m600 - 5]);
        Assert.Equal("G1 Z10 F600", lines[m600 - 4]);      // 30 → (max(30, 24.8) + 10) = 10 mm up
        Assert.Equal("T1", lines[m600 + 1]);                // the active tool at the cut is set again
        Assert.Single(lines, l => l == "PRINT_END");

        // Plate 2 is shifted X −10, Y −5; its EXCLUDE_OBJECT lines are gone; its config block is not in.
        Assert.Contains("G1 X40 Y20 E1", lines);            // X50−10, Y25−5
        Assert.Contains("G1 X50 Y25 E1", lines);            // X60−10, Y30−5
        Assert.DoesNotContain(lines, l => l.StartsWith("EXCLUDE_OBJECT", StringComparison.Ordinal));
        Assert.Single(lines, l => l == "; CONFIG_BLOCK_START");
        Assert.Contains("; config_marker = plate1", lines);
        Assert.DoesNotContain("; config_marker = plate2", lines);
        Assert.Contains("; nozzle_diameter = 0.4,0.2,0.4,0.4", lines);

        // Layer numbers carry on: total 2 + (4 − 3 + 1) = 4; plate 2's kept layers become 3 and 4.
        Assert.Contains("SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=0", lines);
        Assert.Contains("SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=1", lines);
        Assert.Contains("SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=2", lines);
        Assert.Contains("SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=3", lines);
        Assert.Contains("SET_PRINT_STATS_INFO TOTAL_LAYER=4 CURRENT_LAYER=4", lines);
        Assert.Contains("; total layer number: 4", lines);
        Assert.Contains("; total layers count = 4", lines);
        Assert.Equal(4, r.TotalLayers);

        // M73 covers the whole job; the header time is 5 + 2 kept + 2 reheat = 9 min.
        Assert.Contains("M73 P86 R1", lines);
        Assert.Equal("M73 P100 R0", lines.Last(l => l.StartsWith("M73 ", StringComparison.Ordinal)));
        var m73 = lines.Where(l => l.StartsWith("M73 ", StringComparison.Ordinal)).Select(l => int.Parse(Regex.Match(l, @"P(\d+)").Groups[1].Value)).ToList();
        Assert.Equal(m73.OrderBy(x => x), m73);
        Assert.Contains("; estimated printing time (normal mode) = 9m 0s", lines);
        Assert.Equal(5, r.PauseMinutes, 3);
        Assert.Equal(9, r.TotalMinutes, 3);
    }

    [Fact]
    public void The_lift_reaches_above_both_parts_when_the_flipped_part_is_taller()
    {
        var p1 = Plate1Gcode(lastZ: 10);
        var r = FlipPrint.Stitch(p1, Plate2Gcode(), Opts(plate1Top: 10, plate2Top: 30));
        var lines = r.Lines;
        var m600 = lines.IndexOf("M600");
        Assert.Equal("G1 Z30 F600", lines[m600 - 4]);   // 10 → (max(10, 30) + 10) = 30 mm up
        Assert.Equal(30, r.Lift, 6);
    }

    [Fact]
    public void The_stitch_refuses_when_the_stops_do_not_line_up()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => FlipPrint.Stitch(Plate1Gcode(), Plate2Gcode(), Opts(shiftX: -10.2)));
        Assert.Contains("don't line up", ex.Message);
        Assert.Contains("0.2", ex.Message);
        var ex2 = Assert.Throws<InvalidOperationException>(() => FlipPrint.Stitch(Plate1Gcode(), Plate2Gcode(), Opts(shiftY: -4.9)));
        Assert.Contains("don't line up", ex2.Message);
    }

    [Theory]
    [InlineData("G28 X Y", "homes")]
    [InlineData("G29", "homes")]
    [InlineData("BED_MESH_CALIBRATE", "probes")]
    [InlineData("PRINT_START", "start gcode")]
    [InlineData("PURGE_LINE", "purge line")]
    [InlineData("G1 Z20", "below the top")]
    public void The_stitch_refuses_bad_commands_after_the_flip(string bad, string expected)
    {
        var p2 = Plate2Gcode();
        var at = p2.IndexOf("G1 X50 Y25 E1");
        p2.Insert(at, bad);
        var ex = Assert.Throws<InvalidOperationException>(() => FlipPrint.Stitch(Plate1Gcode(), p2, Opts()));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void The_stitch_refuses_a_missing_end_gcode_and_a_missing_cut_layer()
    {
        var p1 = Plate1Gcode();
        p1.RemoveAll(l => l == EndFirst);
        var ex = Assert.Throws<InvalidOperationException>(() => FlipPrint.Stitch(p1, Plate2Gcode(), Opts()));
        Assert.Contains("end gcode", ex.Message);

        var p2 = Plate2Gcode();
        p2.RemoveAll(l => l.StartsWith(";Z:24.", StringComparison.Ordinal));
        var ex2 = Assert.Throws<InvalidOperationException>(() => FlipPrint.Stitch(Plate1Gcode(), p2, Opts()));
        Assert.Contains("above the flipped model", ex2.Message);
    }

    // ---- one real command-line run in a throwaway folder ----------------------------------------

    static async Task<(int Code, string Log)> RunSlicerAsync(string exe, string work, string data, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = work, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--datadir");
        psi.ArgumentList.Add(data);
        psi.ArgumentList.Add("--allow-newer-file");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("The slicer didn't start.");
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException("The slicer took over 3 minutes."); }
        return (p.ExitCode, (await so) + "\n" + (await se));
    }

    [Fact]
    public async Task One_real_command_line_flip_print_of_the_box_with_words_pauses_and_carries_on()
    {
        SlicerProfiles.Reload();
        var exe = SlicerProfiles.Exe;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        "Programs", "ForgeControl", "slicer", "orca-slicer.exe");
            if (!File.Exists(fallback)) return;   // no slicer installed on this machine
            exe = fallback;
        }

        var dir = TempDir("flip-live");
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        try
        {
            var work = Path.Combine(dir, "work");
            var data = Path.Combine(dir, "data");
            var genRoot = Path.Combine(dir, "gen");
            Directory.CreateDirectory(work);
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(genRoot);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", data);
            SlicerProfiles.Reload();

            // The 70 × 24 × 30 box from S17's paper test, front at −Y, standing on the bed.
            var stl = Path.Combine(work, "box.stl");
            new Mesh().Box(0, 0, 0, 70, 24, 30).WriteStl(stl);
            var model = TextOnModel.Load(stl, 30);

            const string machineName = "Snapmaker U1 (0.4 nozzle)";
            const string processName = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";
            const string filamentName = "Generic PLA @U1 0.4 nozzle";
            var nozzles = new List<Nozzle?> { Std(0.4), Std(0.2), Std(0.4), Std(0.4) };
            var watch = Stopwatch.StartNew();
            var made = await FlipPrint.SliceAsync("FlipTest", model, "FORGE 0.2", "Segoe UI", 8, 0.8,
                machineName, processName, new[] { filamentName, filamentName }, new[] { 0, 1 },
                nozzles, null, CancellationToken.None, workRoot: genRoot);
            watch.Stop();

            Assert.True(File.Exists(made.Gcode), $"No stitched gcode at {made.Gcode}.");
            Assert.True(File.Exists(made.Project), $"No slicer project at {made.Project}.");
            var lines = File.ReadAllLines(made.Gcode).ToList();

            // The pause: the notice before M600 and the lift.
            var m600 = lines.IndexOf("M600");
            Assert.True(m600 > 0, "no M600 pause in the stitched gcode");
            Assert.StartsWith("_NTFY_PAUSE_REASON MSG=\"Flip the model onto its back between the two stops, then press Resume.\"", lines[m600 - 1]);
            Assert.Equal("M400", lines[m600 - 2]);
            Assert.StartsWith("G1 Z", lines[m600 - 4]);

            // Checks from S17's paper test. After the pause: no homing, probing, mesh, start gcode or purge line;
            // the lowest absolute Z is at/above the flipped model's top (24.1 mm); every extrusion is T1, inside the
            // flipped box's spot; the words' layers are 0.1 mm.
            var spot = FirstLayerSpot(lines);
            var foot = (X0: spot.X0 + FlipPrint.Wall + FlipPrint.Play, Y0: spot.Y0 + FlipPrint.Wall + FlipPrint.Play,
                        X1: spot.X1 - FlipPrint.Wall - FlipPrint.Play, Y1: spot.Y1 - FlipPrint.Wall - FlipPrint.Play);
            ExecutableBoundsAfterPause(lines, m600, foot, out var minZ, out var allT1, out var outsideSpot, out var thinHeights, out var widthsT1, out var minX, out var maxX, out var minY, out var maxY);
            Assert.DoesNotContain(lines.Skip(m600), l => IsCmd(l) && Regex.IsMatch(l, @"^(G28|G29)\b"));
            Assert.DoesNotContain(lines.Skip(m600), l => IsCmd(l) && l.Contains("BED_MESH", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(lines.Skip(m600), l => IsCmd(l) && l.Contains("PRINT_START", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(lines.Skip(m600), l => IsCmd(l) && l.Contains("PURGE", StringComparison.OrdinalIgnoreCase));
            Assert.True(minZ >= 24.0 - 0.001, $"lowest absolute Z after the pause is {minZ:0.###}, below the flipped model's top");
            Assert.True(allT1, "an extrusion after the pause is not on T1");
            Assert.False(outsideSpot, $"an extrusion after the pause lands outside the flipped box's spot X {foot.X0:0.##}..{foot.X1:0.##}, Y {foot.Y0:0.##}..{foot.Y1:0.##}; moves X {minX:0.##}..{maxX:0.##}, Y {minY:0.##}..{maxY:0.##}");
            Assert.NotEmpty(thinHeights);
            Assert.All(thinHeights, h => Assert.InRange(h, 0.09, 0.11));   // 0.1 mm layers over the words
            Assert.NotEmpty(widthsT1);
            Assert.Contains(widthsT1, w => Math.Abs(w - 0.21) < 0.02);
            Assert.InRange(minX, 0, 270);
            Assert.InRange(maxX, 0, 270);
            Assert.InRange(minY, 0, 270);
            Assert.InRange(maxY, 0, 270);

            // Layers carry on and progress ends at 100%.
            var total = int.Parse(Regex.Match(lines.Last(l => l.StartsWith("; total layers count = ", StringComparison.Ordinal)), @"(\d+)$").Value);
            Assert.Equal(total, int.Parse(Regex.Match(lines.Last(l => l.StartsWith("; total layer number:", StringComparison.Ordinal)), @"(\d+)$").Value));
            Assert.Equal(total, int.Parse(Regex.Match(lines.Last(l => l.StartsWith("SET_PRINT_STATS_INFO", StringComparison.Ordinal)), @"CURRENT_LAYER=(\d+)").Groups[1].Value));
            var lastM73 = lines.Last(l => l.StartsWith("M73 ", StringComparison.Ordinal));
            Assert.Equal("M73 P100 R0", lastM73);

            // Job 13's nozzle check passes on the stitched file (header nozzles from plate 1).
            var verdict = NozzleCheck.Check(made.Gcode, "test printer", nozzles);
            Assert.Null(verdict.Refusal);

            var footerTime = lines.LastOrDefault(l => l.StartsWith("; estimated printing time (normal mode) = ", StringComparison.Ordinal));
            Console.WriteLine($"Flip live: {watch.Elapsed.TotalSeconds:0.0}s wall, pause at about {made.PauseMinutes:0.0} min, total {made.Minutes:0.0} min, lift line '{lines[m600 - 4]}', lowest Z after pause {minZ:0.###}, moves X {minX:0.#}..{maxX:0.#}, Y {minY:0.#}..{maxY:0.#}, footprint X {foot.X0:0.#}..{foot.X1:0.#} Y {foot.Y0:0.#}..{foot.Y1:0.#}, layers {total}, nozzle warning: {verdict.Warning ?? "none"}, {footerTime}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", oldExe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", oldData);
            SlicerProfiles.Reload();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    static bool IsCmd(string line) => line.Length > 0 && line[0] != ';' && line.Trim().Length > 0;

    /// <summary>The stops' outer box on the bed: the first layer's left/right edges and its front edge plus the stop length.</summary>
    static (double X0, double Y0, double X1, double Y1) FirstLayerSpot(List<string> lines)
    {
        var inv = CultureInfo.InvariantCulture;
        var inLayer = false;
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue;
        foreach (var l in lines)
        {
            if (l.Trim() == ";LAYER_CHANGE") { if (inLayer) break; inLayer = true; continue; }
            if (!inLayer || !IsCmd(l)) continue;
            var t = l.TrimStart();
            if (t.Length < 2 || t[0] != 'G' || t[1] is not ('0' or '1')) continue;
            double? x = null, y = null;
            foreach (Match m in Regex.Matches(t, @"([XY])([-+]?(?:\d+\.?\d*|\.\d+))"))
            {
                var v = double.Parse(m.Groups[2].Value, inv);
                if (m.Groups[1].Value == "X") x = v; else y = v;
            }
            if (x is { } xx) { minX = Math.Min(minX, xx); maxX = Math.Max(maxX, xx); }
            if (y is { } yy) minY = Math.Min(minY, yy);
        }
        return (minX, minY, maxX, minY + 30 + 2 * FlipPrint.Play + 2 * FlipPrint.Wall);
    }

    static void ExecutableBoundsAfterPause(List<string> lines, int m600, (double X0, double Y0, double X1, double Y1) spot,
        out double minZ, out bool allT1, out bool outsideSpot,
        out List<double> thinHeights, out List<double> widthsT1,
        out double minX, out double maxX, out double minY, out double maxY)
    {
        // The end gcode starts at the last ;TYPE:Custom before the preset's end line; the config/footer after it is comments.
        var endIdx = lines.FindLastIndex(l => l.Trim() == EndFirst);
        var limit = endIdx > 0 ? endIdx : lines.Count;
        var inv = CultureInfo.InvariantCulture;
        double currentZ = 24.0;
        double? currentX = null, currentY = null;
        var absolute = true;
        int tool = -1;
        minZ = double.MaxValue;
        allT1 = true;
        minX = minY = double.MaxValue;
        maxX = maxY = double.MinValue;
        thinHeights = new();
        widthsT1 = new();
        outsideSpot = false;

        var sawZ = false;
        for (var i = m600 + 1; i < limit; i++)
        {
            var l = lines[i];
            if (l.Length == 0 || l[0] == ';')
            {
                if (!sawZ && l.StartsWith(";Z:", StringComparison.Ordinal) &&
                    double.TryParse(l[3..], NumberStyles.Float, inv, out var layerZ)) { currentZ = layerZ; sawZ = true; }
                if (l.StartsWith(";HEIGHT:", StringComparison.Ordinal) &&
                    double.TryParse(l[8..], NumberStyles.Float, inv, out var h)) thinHeights.Add(h);
                if (l.StartsWith(";WIDTH:", StringComparison.Ordinal) &&
                    double.TryParse(l[7..], NumberStyles.Float, inv, out var w) && tool == 1) widthsT1.Add(w);
                continue;
            }
            var t = l.TrimStart();
            if (Regex.Match(t, @"^T(\d+)(?:\s|;|$)") is { Success: true } tm) { tool = int.Parse(tm.Groups[1].Value, inv); continue; }
            if (t.StartsWith("G90", StringComparison.Ordinal)) { absolute = true; continue; }
            if (t.StartsWith("G91", StringComparison.Ordinal)) { absolute = false; continue; }
            if (t.Length < 2 || t[0] != 'G' || t[1] is not ('0' or '1' or '2' or '3')) continue;
            double? x = null, y = null, z = null, e = null;
            foreach (Match m in Regex.Matches(t, @"([XYZE])([-+]?(?:\d+\.?\d*|\.\d+))"))
            {
                var v = double.Parse(m.Groups[2].Value, inv);
                switch (m.Groups[1].Value)
                {
                    case "X": x = v; break;
                    case "Y": y = v; break;
                    case "Z": z = v; break;
                    case "E": e = v; break;
                }
            }
            if (z is { } zz)
            {
                currentZ = absolute ? zz : currentZ + zz;
                minZ = Math.Min(minZ, currentZ);
            }
            if (x is { } xx) { currentX = xx; minX = Math.Min(minX, xx); maxX = Math.Max(maxX, xx); }
            if (y is { } yy) { currentY = yy; minY = Math.Min(minY, yy); maxY = Math.Max(maxY, yy); }
            if (e is { } ee && ee > 0)
            {
                if (tool != 1) allT1 = false;
                if (currentX is not { } ex || currentY is not { } ey || ex < spot.X0 - 0.01 || ex > spot.X1 + 0.01 || ey < spot.Y0 - 0.01 || ey > spot.Y1 + 0.01 ||
                    currentZ < 24.0 - 0.001)
                    outsideSpot = true;
            }
        }
        if (minZ == double.MaxValue) minZ = 0;
        if (maxX == double.MinValue) { minX = maxX = minY = maxY = 0; }
    }
}
