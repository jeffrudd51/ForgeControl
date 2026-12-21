using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 20: skipping a part of a running print (Klipper's exclude_object).</summary>
[Collection("settings files")]
public class SkipPartsTests
{
    const string JobFile = "ForgeControl/job.gcode";
    const string Start = "t1700000000";

    static JsonObject Sample() => (JsonObject)JsonNode.Parse("""
    {
      "objects": [
        {"name": "Head.STL_ID_0_COPY_0", "center": [100, 100], "polygon": [[90,90],[110,90],[110,110],[90,110]]},
        {"name": "arm_left_id_1_copy_0", "center": [50, 60], "polygon": [[40,50],[60,50],[60,70],[40,70]]},
        {"name": "arm_left_id_2_copy_0", "center": [50, 120], "polygon": [[40,110],[60,110],[60,130],[40,130]]},
        {"name": "Tail.stl", "center": [200, 50], "polygon": [[199, 50]]},
        {"name": "Floating", "polygon": "broken"}
      ],
      "excluded_objects": ["arm_left_id_2_copy_0"],
      "current_object": "Head.STL_ID_0_COPY_0"
    }
    """)!;

    static JsonObject Printing(string state = "printing") => new()
    {
        ["state"] = state, ["filename"] = JobFile, ["start_time"] = 1700000000.0, ["print_duration"] = 12.0,
    };

    static JsonObject TwoParts(JsonObject? exclude = null) => exclude ?? (JsonObject)JsonNode.Parse("""
    {
      "objects": [
        {"name": "alpha.stl", "center": [100, 100], "polygon": [[90,90],[110,90],[110,110],[90,110]]},
        {"name": "beta.stl", "center": [200, 100], "polygon": [[190,90],[210,90],[210,110],[190,110]]}
      ],
      "excluded_objects": [],
      "current_object": "alpha.stl"
    }
    """)!;

    static PrinterViewModel U1(string state, JsonObject exclude, string[]? objects = null)
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "U1", Host = "10.0.0.51" });
        var dict = new Dictionary<string, JsonObject>
        {
            ["print_stats"] = Printing(state),
            ["exclude_object"] = exclude,
            ["toolhead"] = new JsonObject { ["axis_minimum"] = new JsonArray(0.0, 0.0, -6.0), ["axis_maximum"] = new JsonArray(271.0, 335.0, 275.0) },
        };
        p.Moonraker.InjectForTests(LinkState.Online, dict, objects ?? new[] { "print_stats", "exclude_object", "toolhead", "ace" });
        p.RefreshForTests();
        return p;
    }

    // ---- state to parts, labels and numbering -----------------------------------------------------

    [Fact]
    public void The_state_gives_parts_with_labels_prints_skips_and_drawable_outlines()
    {
        var parts = SkipParts.Read(Sample());
        Assert.Equal(5, parts.Count);

        // Labels: .STL, _ID_n_COPY_n and underscores dropped; equal labels numbered.
        Assert.Equal(new[] { "Head", "arm left (1)", "arm left (2)", "Tail", "Floating" }, parts.Select(p => p.Label));
        Assert.Equal("Head.STL_ID_0_COPY_0", parts[0].Name);   // the exact name is kept for the command

        // Only the current object prints; only excluded_objects are skipped.
        Assert.True(parts[0].Printing);
        Assert.All(parts.Skip(1), p => Assert.False(p.Printing));
        Assert.True(parts[2].Skipped);
        Assert.All(parts.Where((_, i) => i != 2), p => Assert.False(p.Skipped));

        // A good polygon is kept; a broken one becomes a small square at the centre; no centre: not drawn.
        Assert.True(parts[0].Drawable);
        Assert.Equal(4, parts[0].Points.Count);
        Assert.True(parts[3].Drawable);
        Assert.Equal(4, parts[3].Points.Count);
        Assert.All(parts[3].Points, pt =>
        {
            Assert.InRange(pt.X, 200 - SkipParts.SquareHalf, 200 + SkipParts.SquareHalf);
            Assert.InRange(pt.Y, 50 - SkipParts.SquareHalf, 50 + SkipParts.SquareHalf);
        });
        Assert.False(parts[4].Drawable);
        Assert.Empty(parts[4].Points);

        // One line for Claude: printing and skipped marked.
        Assert.Equal("Head (printing), arm left (1), arm left (2) (skipped), Tail, Floating", SkipParts.ListText(Sample()));
    }

    [Fact]
    public void Labels_drop_the_slicer_parts_and_number_equal_ones()
    {
        Assert.Equal("patch 1", SkipParts.Label("patch_1.stl_id_0_copy_0"));
        Assert.Equal("CYLINDER 2", SkipParts.Label("CYLINDER_2_STL_ID_2_COPY_0"));
        Assert.Equal("My Model", SkipParts.Label("My_Model.STL"));
        Assert.Equal("dragon", SkipParts.Label("dragon"));
        Assert.Equal("odd-name", SkipParts.Label("odd-name"));

        // Two parts with the same readable label get (1) and (2), in the printer's order.
        var same = (JsonObject)JsonNode.Parse("""
        {
          "objects": [
            {"name": "dragon.stl_id_0_copy_0", "center": [10, 10]},
            {"name": "dragon.stl_id_1_copy_0", "center": [20, 20]},
            {"name": "base.stl", "center": [30, 30]}
          ],
          "excluded_objects": [], "current_object": ""
        }
        """)!;
        Assert.Equal(new[] { "dragon (1)", "dragon (2)", "base" }, SkipParts.Read(same).Select(p => p.Label));
    }

    [Fact]
    public void The_map_shows_the_plate_not_how_far_the_head_travels()
    {
        // A real U1 reports 271 x 335: the toolheads park behind the plate.
        var p = U1("printing", TwoParts());
        Assert.Equal((0d, 0d, 270d, 270d), p.SkipBed);
    }

    [Fact]
    public void A_name_two_parts_share_is_never_guessed()
    {
        var same = SkipParts.Read((JsonObject)JsonNode.Parse("""
        {"objects": [{"name": "HEAD.STL_ID_0_COPY_0"}, {"name": "HEAD.STL_ID_0_COPY_1"}, {"name": "BASE.STL_ID_1_COPY_0"}]}
        """)!);
        Assert.Equal(2, SkipParts.Resolve(same, "head").Count);
        Assert.Equal("HEAD.STL_ID_0_COPY_1", Assert.Single(SkipParts.Resolve(same, "head (2)")).Name);
        Assert.Equal("HEAD.STL_ID_0_COPY_0", Assert.Single(SkipParts.Resolve(same, "HEAD.STL_ID_0_COPY_0")).Name);
        Assert.Single(SkipParts.Resolve(same, "base"));
        Assert.Empty(SkipParts.Resolve(same, "tail"));
        Assert.Empty(SkipParts.Resolve(same, " "));
        Assert.False(SkipParts.IsSafeName("HEAD\n"));
    }

    // ---- refusals and the command -----------------------------------------------------------------

    [Fact]
    public void Only_safe_names_are_sent_in_the_one_exclude_object_command()
    {
        Assert.Equal("EXCLUDE_OBJECT NAME=Head.STL_ID_0_COPY_0", SkipParts.CommandFor("Head.STL_ID_0_COPY_0"));
        Assert.Equal("EXCLUDE_OBJECT NAME=part-1_v2(+copy)(2).stl", SkipParts.CommandFor("part-1_v2(+copy)(2).stl"));

        Assert.True(SkipParts.IsSafeName("patch_1.stl"));
        Assert.True(SkipParts.IsSafeName("M3_HEX_NUT_STL_(INSTANCE_3)"));
        Assert.True(SkipParts.IsSafeName("a-b+c.d(e)f9"));
        Assert.False(SkipParts.IsSafeName(""));
        Assert.False(SkipParts.IsSafeName("part name"));      // a space
        Assert.False(SkipParts.IsSafeName("part;G28"));      // a second command
        Assert.False(SkipParts.IsSafeName("part\nG28"));
        Assert.False(SkipParts.IsSafeName("part/1"));
        Assert.False(SkipParts.IsSafeName("part\"x"));
        Assert.DoesNotContain("RESET", SkipParts.CommandFor("x"));
        Assert.DoesNotContain("CURRENT", SkipParts.CommandFor("x"));
    }

    [Fact]
    public void Every_refusal_has_its_own_sentence()
    {
        var opened = new SkipParts.PrintIdentity(JobFile, Start);
        var now = opened;

        // Safe to skip: an unskipped part while two or more are left.
        Assert.Null(SkipParts.WhyNot(TwoParts(), Printing(), "alpha.stl", opened, now));

        // Unknown name.
        Assert.Equal(SkipParts.Unknown, SkipParts.WhyNot(TwoParts(), Printing(), "gamma.stl", opened, now));

        // Already skipped.
        var oneGone = (JsonObject)TwoParts().DeepClone();
        oneGone["excluded_objects"] = new JsonArray("beta.stl");
        Assert.Equal(SkipParts.AlreadySkipped, SkipParts.WhyNot(oneGone, Printing(), "beta.stl", opened, now));

        // Odd characters, even if the printer's state somehow lists such a name.
        var odd = (JsonObject)TwoParts().DeepClone();
        ((JsonArray)odd["objects"]!).Add(new JsonObject { ["name"] = "bad;name", ["center"] = new JsonArray(1, 1) });
        Assert.Equal(SkipParts.UnsafeName, SkipParts.WhyNot(odd, Printing(), "bad;name", opened, now));

        // The last part left can't be skipped.
        Assert.Equal("That's the last part: cancel the print instead.",
            SkipParts.WhyNot(oneGone, Printing("paused"), "alpha.stl", opened, now));

        // Not printing (or paused).
        Assert.Equal(SkipParts.NotRunning, SkipParts.WhyNot(TwoParts(), Printing("standby"), "alpha.stl", opened, now));
        Assert.Equal(SkipParts.NotRunning, SkipParts.WhyNot(TwoParts(), Printing("complete"), "alpha.stl", opened, now));

        // Another print since the window opened: a different file, or the same file started again.
        Assert.Equal(SkipParts.Changed, SkipParts.WhyNot(TwoParts(), Printing("printing"), "alpha.stl", opened,
            new SkipParts.PrintIdentity("ForgeControl/other.gcode", Start)));
        Assert.Equal(SkipParts.Changed, SkipParts.WhyNot(TwoParts(), Printing("printing"), "alpha.stl", opened,
            new SkipParts.PrintIdentity(JobFile, "t1700009999")));
        Assert.Equal(SkipParts.Changed, SkipParts.WhyNot(TwoParts(), Printing("printing"), "alpha.stl", opened,
            SkipParts.PrintIdentity.None));
    }

    // ---- the card button and the subscription ---------------------------------------------------

    [Fact]
    public async Task Skip_is_offered_only_for_a_u1_that_lists_exclude_object_with_two_or_more_parts()
    {
        // A U1 printing two labelled parts: the button shows.
        var u1 = U1("printing", TwoParts());
        Assert.True(u1.Features.ExcludeObject);
        Assert.True(u1.HasSkipParts);
        Assert.Equal(2, u1.SkipList.Count);
        // Paused too.
        Assert.True(U1("paused", TwoParts()).HasSkipParts);
        // One part only (or no labels): no button.
        var one = (JsonObject)TwoParts().DeepClone();
        ((JsonArray)one["objects"]!).RemoveAt(1);
        Assert.False(U1("printing", one).HasSkipParts);
        Assert.False(U1("printing", new JsonObject { ["objects"] = new JsonArray(), ["excluded_objects"] = new JsonArray() }).HasSkipParts);
        // Not printing: no button.
        Assert.False(U1("standby", TwoParts()).HasSkipParts);
        Assert.False(U1("complete", TwoParts()).HasSkipParts);

        // A U1 whose object list has no exclude_object: no button and no skip.
        var noEx = U1("printing", TwoParts(), new[] { "print_stats", "toolhead", "ace" });
        Assert.False(noEx.Features.ExcludeObject);
        Assert.False(noEx.HasSkipParts);
        Assert.False((await noEx.SkipPartAsync("alpha.stl", new SkipParts.PrintIdentity(JobFile, Start))).Ok);

        // A Kobra never shows the button (even with exclude_object in its list).
        var kobra = new PrinterViewModel(new PrinterConfig { Name = "S1", Host = "10.0.0.50", Kind = PrinterKind.Kobra });
        kobra.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject>
        {
            ["print_stats"] = Printing(), ["exclude_object"] = TwoParts(),
            ["toolhead"] = new JsonObject { ["axis_minimum"] = new JsonArray(0, 0, 0), ["axis_maximum"] = new JsonArray(250, 250, 250) },
        }, new[] { "print_stats", "extruder", "mmu", "exclude_object", "toolhead", "ace" }, "Anycubic Kobra S1");
        kobra.RefreshForTests();
        Assert.False(kobra.Features.ExcludeObject);
        Assert.False(kobra.HasSkipParts);
        Assert.Equal("This printer doesn't offer that.", (await kobra.SkipPartAsync("alpha.stl", new SkipParts.PrintIdentity(JobFile, Start))).Message);
    }

    [Fact]
    public void The_subscription_adds_exclude_object_only_when_the_printer_lists_it()
    {
        var with = SkipPartsTestsSet("print_stats", "exclude_object", "mmu");
        Assert.Contains("exclude_object", MoonrakerClient.ObjectsToSubscribe(with));
        var without = SkipPartsTestsSet("print_stats", "extruder", "mmu");
        Assert.DoesNotContain("exclude_object", MoonrakerClient.ObjectsToSubscribe(without));
        // Before the printer's list is known, the usual list is asked for (exclude_object included).
        Assert.Contains("exclude_object", MoonrakerClient.ObjectsToSubscribe(null));
        // The older objects are still asked for.
        Assert.Contains("print_stats", MoonrakerClient.ObjectsToSubscribe(with));
        Assert.Contains("mmu", MoonrakerClient.ObjectsToSubscribe(with));
    }

    static IReadOnlySet<string> SkipPartsTestsSet(params string[] names) => names.ToHashSet(StringComparer.Ordinal);

    // ---- the phone and Claude's tool ------------------------------------------------------------

    [Fact]
    public async Task The_phone_checks_the_part_name_and_print_against_the_printer()
    {
        var p = U1("printing", TwoParts());
        var opened = new SkipParts.PrintIdentity(JobFile, Start);
        // Unknown name: refused, with the reason the phone shows.
        Assert.Equal(SkipParts.Unknown, await PhoneServer.SkipAsync(p, new PhoneSkipRequest("U1", "gamma.stl", JobFile, Start)));
        // An odd name is never sent.
        Assert.Equal(SkipParts.UnsafeName, await PhoneServer.SkipAsync(p, new PhoneSkipRequest("U1", "alpha;G28", JobFile, Start)));
        // The print the page showed is not the one running now.
        Assert.Equal(SkipParts.Changed, await PhoneServer.SkipAsync(p, new PhoneSkipRequest("U1", "alpha.stl", JobFile, "t1700009999")));
        // Not printing.
        var idle = U1("standby", TwoParts());
        Assert.Equal(SkipParts.NotRunning, await PhoneServer.SkipAsync(idle, new PhoneSkipRequest("U1", "alpha.stl", JobFile, Start)));
        // The running print's identity comes from print_stats.start_time here.
        Assert.Equal(opened, await SkipParts.IdentityAsync(p));
    }

    [Fact]
    public void Claudes_tools_have_skip_part_and_the_identity_reads_the_start()
    {
        var list = ClaudeTools.List();
        Assert.Contains(list, t => t?["name"]?.ToString() == "skip_part");
        var tool = list.First(t => t?["name"]?.ToString() == "skip_part")!;
        Assert.Contains("part", tool["inputSchema"]!["properties"]!.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("can't be brought back", tool["description"]!.ToString());
        Assert.Contains("Only when the person asked", tool["description"]!.ToString());
    }

    // ---- a pretend printer on 127.0.0.1 (never a real one) --------------------------------------

    [Fact]
    public async Task A_confirmed_skip_sends_the_exact_command_and_returns_once_the_printer_lists_it()
    {
        await using var printer = new PretendPrinter();
        var p = printer.Printer();
        try
        {
            await printer.WaitOnlineAsync(p);
            Assert.True(p.HasSkipParts, "the pretend printer's two parts were not read");
            var opened = await SkipParts.IdentityAsync(p);
            Assert.Equal(new SkipParts.PrintIdentity(JobFile, Start), opened);

            var result = await p.SkipPartAsync("alpha.stl", opened, TimeSpan.FromSeconds(5));
            Assert.True(result.Ok, result.Message);
            Assert.Equal("alpha is skipped.", result.Message);
            // Exactly one command, exactly this text.
            Assert.Equal(new[] { "EXCLUDE_OBJECT NAME=alpha.stl" }, printer.Scripts);
            Assert.True(SkipParts.IsSkipped(p.Status("exclude_object"), "alpha.stl"));
        }
        finally { await p.DisposeAsync(); }
    }

    [Fact]
    public async Task A_skip_the_printer_does_not_confirm_says_so()
    {
        await using var printer = new PretendPrinter { Confirm = false };
        var p = printer.Printer();
        try
        {
            await printer.WaitOnlineAsync(p);
            var opened = await SkipParts.IdentityAsync(p);
            var result = await p.SkipPartAsync("alpha.stl", opened, TimeSpan.FromMilliseconds(350));
            Assert.False(result.Ok);
            Assert.Equal("The printer didn't confirm the skip.", result.Message);
            Assert.Equal(new[] { "EXCLUDE_OBJECT NAME=alpha.stl" }, printer.Scripts);
            Assert.False(SkipParts.IsSkipped(p.Status("exclude_object"), "alpha.stl"));
        }
        finally { await p.DisposeAsync(); }
    }

    [Fact]
    public async Task Another_print_since_the_window_opened_sends_nothing()
    {
        await using var printer = new PretendPrinter();
        var p = printer.Printer();
        try
        {
            await printer.WaitOnlineAsync(p);
            var opened = new SkipParts.PrintIdentity(JobFile, "t1699999999");
            var result = await p.SkipPartAsync("alpha.stl", opened, TimeSpan.FromMilliseconds(350));
            Assert.False(result.Ok);
            Assert.Equal(SkipParts.Changed, result.Message);
            Assert.Empty(printer.Scripts);   // nothing was sent at all
        }
        finally { await p.DisposeAsync(); }
    }

    // ---- one real slice in a throwaway folder ------------------------------------------------------

    static string TempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"fc-{tag}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(dir);
        return dir;
    }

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
    public void A_converted_project_gets_labels_without_the_bambu_setting_that_stops_the_slicer()
    {
        SlicerProfiles.Reload();
        if (string.IsNullOrEmpty(SlicerProfiles.Exe) || !File.Exists(SlicerProfiles.Exe)) return;   // no slicer on this machine
        var dir = TempDir("skip-flush");
        try
        {
            var from = Path.Combine(dir, "from.3mf");
            var to = Path.Combine(dir, "to.3mf");
            var cfg = new JsonObject
            {
                ["exclude_object"] = "0", ["support_object_skip_flush"] = "1", ["layer_height"] = "0.2",
                ["filament_colour"] = new JsonArray("#FF0000"), ["different_settings_to_system"] = new JsonArray("", "", ""),
            };
            using (var zip = ZipFile.Open(from, ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("Metadata/project_settings.config").Open()))
                w.Write(cfg.ToJsonString());
            ProjectConverter.ApplyPresets(from, to, cfg, "Snapmaker U1 (0.4 nozzle)", "0.20 Standard @Snapmaker U1 (0.4 nozzle)",
                                          new[] { "Generic PLA @U1 0.4 nozzle" });
            using var made = ZipFile.OpenRead(to);
            using var r = new StreamReader(made.GetEntry("Metadata/project_settings.config")!.Open());
            var got = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
            Assert.Equal("1", got["exclude_object"]?.ToString());
            Assert.Equal("0", got["support_object_skip_flush"]?.ToString());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task One_real_slice_of_two_objects_has_exclude_object_labels_for_both()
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
        var dir = TempDir("skip-live");
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        try
        {
            var work = Path.Combine(dir, "work");
            var data = Path.Combine(dir, "data");
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(work);
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(outDir);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", data);
            SlicerProfiles.Reload();

            const string machineName = "Snapmaker U1 (0.4 nozzle)";
            const string processName = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";
            const string filamentName = "Generic PLA @U1 0.4 nozzle";
            var machine = SlicerProfiles.Flatten("machine", machineName);
            machine["curr_bed_type"] = "Textured PEI Plate";
            var process = SlicerProfiles.Flatten("process", processName);
            process["compatible_printers"] = new JsonArray(JsonValue.Create(machineName));
            process["compatible_printers_condition"] = "";
            process["exclude_object"] = "1";
            var fil = SlicerProfiles.Flatten("filament", filamentName);
            var machineFile = Path.Combine(work, "machine.json");
            var processFile = Path.Combine(work, "process.json");
            var filFile = Path.Combine(work, "fil.json");
            File.WriteAllText(machineFile, machine.ToJsonString());
            File.WriteAllText(processFile, process.ToJsonString());
            File.WriteAllText(filFile, fil.ToJsonString());

            var one = Path.Combine(work, "one.stl");
            var two = Path.Combine(work, "two.stl");
            new Mesh().Box(0, 0, 0, 20, 20, 20).WriteStl(one);
            new Mesh().Box(0, 0, 0, 20, 20, 20).WriteStl(two);

            var lay = await RunSlicerAsync(exe, work, data, new[]
            {
                "--load-settings", $"{machineFile};{processFile}",
                "--load-filaments", filFile,
                "--arrange", "1",
                "--export-3mf", "two.3mf",
                "--outputdir", work,
                one, two,
            });
            Assert.True(lay.Code == 0, $"layout failed (code {lay.Code}): {lay.Log}");
            var project = Path.Combine(work, "two.3mf");
            Assert.True(File.Exists(project), "the slicer didn't write the project");

            // What the project carries, as a converted project does.
            using (var zip = ZipFile.OpenRead(project))
            using (var r = new StreamReader(zip.GetEntry("Metadata/project_settings.config")!.Open()))
            {
                var cfg = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
                Assert.Equal("1", cfg["exclude_object"]?.ToString());
            }

            var sliced = await RunSlicerAsync(exe, work, data, new[]
            {
                "--slice", "0", "--load-settings", machineFile, "--outputdir", outDir, project,
            });
            Assert.True(sliced.Code == 0, $"slice failed (code {sliced.Code}): {sliced.Log}");
            var gcodes = Directory.GetFiles(outDir, "*.gcode");
            Assert.Single(gcodes);
            var lines = File.ReadAllLines(gcodes[0]);
            var names = lines.Where(l => l.StartsWith("EXCLUDE_OBJECT_DEFINE ", StringComparison.Ordinal))
                             .Select(l => Regex.Match(l, @"NAME=([^\s]+)").Groups[1].Value).ToList();
            Assert.Equal(2, names.Count);
            Assert.Contains(names, n => n.Contains("one", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(names, n => n.Contains("two", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", oldExe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", oldData);
            SlicerProfiles.Reload();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>A pretend Moonraker over a websocket on 127.0.0.1: the objects, and one script reply.</summary>
    sealed class PretendPrinter : IAsyncDisposable
    {
        public bool Confirm { get; set; } = true;
        public List<string> Scripts { get; } = new();
        public int Port { get; }
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _cts = new();
        readonly Task _loop;

        public PretendPrinter()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        public PrinterViewModel Printer() =>
            new(new PrinterConfig { Name = "Pretend", Host = "127.0.0.1", MoonrakerPort = Port });

        public async Task WaitOnlineAsync(PrinterViewModel p)
        {
            p.Start();
            for (var i = 0; i < 200 && !(p.IsOnline && p.Status("exclude_object") != null); i++) await Task.Delay(50);
            Assert.True(p.IsOnline, "the pretend printer didn't come online");
        }

        JsonObject Status() => new()
        {
            ["print_stats"] = new JsonObject { ["state"] = "printing", ["filename"] = JobFile, ["print_duration"] = 12.0, ["total_duration"] = 12.0 },
            ["exclude_object"] = new JsonObject
            {
                ["objects"] = new JsonArray(
                    new JsonObject { ["name"] = "alpha.stl", ["center"] = new JsonArray(100.0, 100.0),
                        ["polygon"] = new JsonArray(new JsonArray(90.0, 90.0), new JsonArray(110.0, 90.0), new JsonArray(110.0, 110.0), new JsonArray(90.0, 110.0)) },
                    new JsonObject { ["name"] = "beta.stl", ["center"] = new JsonArray(200.0, 100.0),
                        ["polygon"] = new JsonArray(new JsonArray(190.0, 90.0), new JsonArray(210.0, 90.0), new JsonArray(210.0, 110.0), new JsonArray(190.0, 110.0)) }),
                ["excluded_objects"] = new JsonArray(),
                ["current_object"] = "alpha.stl",
            },
            ["toolhead"] = new JsonObject { ["axis_minimum"] = new JsonArray(0.0, 0.0, -5.0), ["axis_maximum"] = new JsonArray(270.0, 270.0, 270.0) },
            ["virtual_sdcard"] = new JsonObject { ["progress"] = 0.2 },
        };

        async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { break; }
                if (!ctx.Request.IsWebSocketRequest) { ctx.Response.StatusCode = 404; ctx.Response.Close(); continue; }
                var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
                _ = HandleAsync(ws);
            }
        }

        async Task HandleAsync(WebSocket ws)
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(buffer, _cts.Token);
                        if (r.MessageType == WebSocketMessageType.Close) return;
                        ms.Write(buffer, 0, r.Count);
                    } while (!r.EndOfMessage);
                    var req = JsonNode.Parse(Encoding.UTF8.GetString(ms.ToArray())) as JsonObject;
                    var id = req?["id"];
                    var method = req?["method"]?.ToString() ?? "";
                    JsonNode? result = null;
                    switch (method)
                    {
                        case "server.connection.identify": result = "ok"; break;
                        case "server.info": result = new JsonObject { ["klippy_state"] = "ready" }; break;
                        case "printer.info": result = new JsonObject { ["device_type"] = "Snapmaker U1" }; break;
                        case "printer.objects.list":
                            result = new JsonObject { ["objects"] = new JsonArray("print_stats", "exclude_object", "toolhead", "virtual_sdcard", "ace", "extruder", "heater_bed", "idle_timeout", "pause_resume", "display_status", "webhooks") };
                            break;
                        case "printer.objects.subscribe":
                            result = new JsonObject { ["status"] = Status() };
                            break;
                        case "server.files.metadata":
                            result = new JsonObject { ["filename"] = JobFile, ["print_start_time"] = 1700000000.0, ["job_id"] = "job-1" };
                            break;
                        case "printer.gcode.script":
                            var script = req?["params"]?["script"]?.ToString() ?? "";
                            lock (Scripts) Scripts.Add(script);
                            result = "ok";
                            break;
                        case "printer.objects.query":
                            result = new JsonObject { ["status"] = Status() };
                            break;
                    }
                    if (id != null)
                        await SendAsync(ws, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id!.DeepClone(), ["result"] = result });
                    // After the reply to the skip command, tell the client the part is now skipped.
                    if (method == "printer.gcode.script" && Confirm)
                    {
                        var script = req?["params"]?["script"]?.ToString() ?? "";
                        if (script.StartsWith("EXCLUDE_OBJECT NAME=", StringComparison.Ordinal))
                        {
                            var name = script["EXCLUDE_OBJECT NAME=".Length..];
                            var ex = (JsonObject)Status()["exclude_object"]!.DeepClone();
                            ex["excluded_objects"] = new JsonArray(name);
                            await SendAsync(ws, new JsonObject
                            {
                                ["jsonrpc"] = "2.0", ["method"] = "notify_status_update",
                                ["params"] = new JsonArray(new JsonObject { ["exclude_object"] = ex }),
                            });
                        }
                    }
                }
            }
            catch { /* the test closes the socket */ }
        }

        static Task SendAsync(WebSocket ws, JsonObject msg) =>
            ws.SendAsync(Encoding.UTF8.GetBytes(msg.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { await _loop; } catch { }
            _cts.Dispose();
        }
    }
}
