using System.IO;
using System.Text.Json;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The Keep / Don't keep ask as paired PCs see it: the server's list, the answer endpoint, and an old server's status.</summary>
public class KeepAskTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-keep-" + Guid.NewGuid().ToString("N")[..8]);
    public KeepAskTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    string Gcode(string name = "a.gcode")
    {
        var f = Path.Combine(_dir, name);
        File.WriteAllText(f, $"G28\nT0\nG1 X1\n; CONFIG_BLOCK_START\n; printer_settings_id = Forge One (0.4 nozzle)\n; print_settings_id = 0.20 Standard\n; CONFIG_BLOCK_END\n");
        return f;
    }

    /// <summary>A Library project whose print ended well: its plate waits for Keep / Don't keep.</summary>
    ProjectInfo Waiting(string name, string printer = "Forge One", string gcode = "a.gcode")
    {
        var p = ProjectStore.CreateFromPlates(Path.Combine(_dir, "lib"), name, PlateImporter.Read([Gcode(gcode)]), [], "");
        Assert.True(ProjectStore.RecordPrint(p.Folder, 0, printer, 100, 100, gcode, new RunPlate { Started = DateTime.Now.AddSeconds(1) }));
        return ProjectStore.Load(p.Folder)!;
    }

    static PrinterViewModel Printer(string name) => new(new PrinterConfig { Name = name, Host = "10.0.0.51" });

    [Fact]
    public void The_server_sends_one_ask_per_printer_with_the_newest_and_its_text()
    {
        var first = Waiting("Bunny One");
        var second = Waiting("Bunny Two", gcode: "b.gcode");
        var other = Waiting("Duck", printer: "Forge Two");
        var stale = Waiting("Gone", gcode: "c.gcode");
        ProjectStore.DontKeepPrint(stale.Folder, 0);        // answered already: its ask is dead

        var s = new AppSettings();
        s.KeepAsks.Add(new KeepAsk { Folder = first.Folder, Plate = 0, Printer = "Forge One" });
        s.KeepAsks.Add(new KeepAsk { Folder = second.Folder, Plate = 0, Printer = "Forge One" });
        s.KeepAsks.Add(new KeepAsk { Folder = other.Folder, Plate = 0, Printer = "Forge Two" });
        s.KeepAsks.Add(new KeepAsk { Folder = stale.Folder, Plate = 0, Printer = "Forge Three" });

        var items = PlateRuns.KeepItems(s, [Printer("Forge One"), Printer("Forge Two"), Printer("Forge Three")], out var changed);

        Assert.True(changed);
        Assert.DoesNotContain(s.KeepAsks, a => a.Folder == stale.Folder);
        Assert.Contains(s.KeepAsks, a => a.Folder == first.Folder);         // live asks stay
        Assert.Equal(2, items.Count);                                      // Forge Three has no live ask

        var one = items.Single(i => i.Printer == "Forge One");
        Assert.Equal($"Printed well? Keep the settings {second.Title} printed with · 1 more waiting", one.Text);
        Assert.Equal(Path.GetFileName(second.Folder), one.Folder);
        Assert.Equal(0, one.Plate);

        Assert.Equal($"Printed well? Keep the settings {other.Title} printed with", items.Single(i => i.Printer == "Forge Two").Text);
        foreach (var item in items)
        {
            Assert.DoesNotContain(_dir, item.Text);                        // no path in the card's line
            Assert.DoesNotContain("\\", item.Folder);                      // and the API carries only the folder name
            Assert.DoesNotContain("/", item.Folder);
        }

        // What /api/status sends (camelCase web JSON), read back as the client does.
        var json = JsonSerializer.Serialize(new HubStatus([], [], "0.1.0-alpha.57", 0) { Keep = items }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("\"keep\":[", json);
        var status = JsonSerializer.Deserialize<HubStatus>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(items, status.Keep);
        Assert.Equal(one, status.AskFor("Forge One"));
        Assert.Null(status.AskFor("Forge Three"));
    }

    [Fact]
    public void An_olderversion_servers_status_without_the_keep_field_shows_no_ask_and_no_error()
    {
        var old = """{"pending":[],"printers":[{"name":"Forge One","origin":null,"popsUpOn":"","nextUp":null}],"version":"0.1.0-alpha.56","queued":0}""";
        var status = JsonSerializer.Deserialize<HubStatus>(old, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Null(status.Keep);
        Assert.Null(status.AskFor("Forge One"));
        Assert.Empty(status.Pending);
        Assert.Equal("Forge One", status.Printers[0].Name);
    }

    [Fact]
    public void The_answer_endpoint_keeps_or_drops_a_print_and_gives_404_for_an_unknown_ask()
    {
        bool Answer(AppSettings s, KeepAnswer r) => PlateRuns.AnswerKeep(s, r.Folder, r.Plate, r.Keep, save: false);

        // Keep: the waiting print becomes the one Print again uses, and the ask goes.
        var good = Waiting("Bunny");
        var s = new AppSettings();
        s.KeepAsks.Add(new KeepAsk { Folder = good.Folder, Plate = 0, Printer = "Forge One" });
        var ok = HubActions.AnswerKeep(new KeepAnswer(Path.GetFileName(good.Folder), 0, true), (f, p, k) => Answer(s, new KeepAnswer(f, p, k)));
        Assert.Equal(200, Assert.IsType<JsonHttpResult<SaveReply>>(ok).StatusCode ?? 200);
        Assert.Empty(s.KeepAsks);
        var kept = ProjectStore.Load(good.Folder)!;
        Assert.NotNull(kept.Plates[0].LastPrint);
        Assert.Null(kept.Plates[0].ToKeep);
        Assert.True(kept.WasPrinted(0));

        // The same answer again (the other PC already answered): 404, and nothing changes.
        var again = HubActions.AnswerKeep(new KeepAnswer(Path.GetFileName(good.Folder), 0, true), (f, p, k) => Answer(s, new KeepAnswer(f, p, k)));
        Assert.Equal(404, Assert.IsType<JsonHttpResult<HubError>>(again).StatusCode);

        // Don't keep: the waiting print goes and nothing is kept.
        var bad = Waiting("Duck", gcode: "b.gcode");
        s.KeepAsks.Add(new KeepAsk { Folder = bad.Folder, Plate = 0, Printer = "Forge One" });
        var dropped = HubActions.AnswerKeep(new KeepAnswer(Path.GetFileName(bad.Folder), 0, false), (f, p, k) => Answer(s, new KeepAnswer(f, p, k)));
        Assert.Equal(200, Assert.IsType<JsonHttpResult<SaveReply>>(dropped).StatusCode ?? 200);
        Assert.Empty(s.KeepAsks);
        var gone = ProjectStore.Load(bad.Folder)!;
        Assert.Null(gone.Plates[0].LastPrint);
        Assert.Null(gone.Plates[0].ToKeep);
        Assert.False(gone.WasPrinted(0));

        // A plate or folder nobody asked about: 404.
        var unknown = HubActions.AnswerKeep(new KeepAnswer("no-such-project", 0, true), (f, p, k) => Answer(s, new KeepAnswer(f, p, k)));
        Assert.Equal(404, Assert.IsType<JsonHttpResult<HubError>>(unknown).StatusCode);
        var wrongPlate = Waiting("Goose", gcode: "c.gcode");
        s.KeepAsks.Add(new KeepAsk { Folder = wrongPlate.Folder, Plate = 0, Printer = "Forge One" });
        var miss = HubActions.AnswerKeep(new KeepAnswer(Path.GetFileName(wrongPlate.Folder), 1, true), (f, p, k) => Answer(s, new KeepAnswer(f, p, k)));
        Assert.Equal(404, Assert.IsType<JsonHttpResult<HubError>>(miss).StatusCode);
        Assert.Single(s.KeepAsks);                                          // the real ask still waits
    }
}
