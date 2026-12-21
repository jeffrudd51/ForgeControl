using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 22: the share picture (size, with/without a photo, a long name, each tick box) and print ratings (kept, changed, cleared, old files).</summary>
public class ShareAndRatingTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-share-" + Guid.NewGuid().ToString("N")[..8]);
    public ShareAndRatingTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // A real 1 × 1 PNG: WPF decodes it, so the picture path is exercised like a camera photo or a model picture.
    static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    static (int W, int H) Size(byte[] png) => TextMesh.OnSta(() =>
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = new MemoryStream(png);
        img.EndInit();
        return (img.PixelWidth, img.PixelHeight);
    });

    static SharePrint Info(string name = "Switch 2 Grips") =>
        new(name, "Forge One", 3900, 42.4, new[] { "#E53935", "#1E88E5", "#FDD835" }, TinyPng);

    [Fact]
    public void The_picture_is_1080_by_1350_with_a_photo_and_without_one()
    {
        var info = Info();
        var withPhoto = SharePicture.Render(info, TinyPng, ShareTicks.All);
        var withoutPhoto = SharePicture.Render(info, null, ShareTicks.All);          // no print photo: the model's picture
        var noPicture = SharePicture.Render(info with { ModelPicture = null }, null, ShareTicks.All);
        Assert.Equal((1080, 1350), Size(withPhoto));
        Assert.Equal((1080, 1350), Size(withoutPhoto));
        Assert.Equal((1080, 1350), Size(noPicture));

        Assert.Equal("photo", SharePicture.ContentFor(info, TinyPng, ShareTicks.All).Picture);
        Assert.Equal("model", SharePicture.ContentFor(info, null, ShareTicks.All).Picture);
        Assert.Equal("none", SharePicture.ContentFor(info with { ModelPicture = null }, null, ShareTicks.All).Picture);
    }

    [Fact]
    public void A_long_name_wraps_to_two_lines_and_still_makes_a_1080_by_1350_picture()
    {
        var longName = string.Join(" ", Enumerable.Repeat("Extraordinarily Long Project Name With Many Words", 8));
        var info = Info(longName);
        var content = SharePicture.ContentFor(info, null, ShareTicks.All);
        Assert.InRange(content.NameLines.Count, 1, 2);
        Assert.All(content.NameLines, l => Assert.False(string.IsNullOrWhiteSpace(l)));
        Assert.Equal((1080, 1350), Size(SharePicture.Render(info, null, ShareTicks.All)));
        // A single very long word is split rather than running off the picture.
        var word = new string('W', 120);
        Assert.InRange(SharePicture.FitName(word, 952, out _).Count, 1, 2);
    }

    [Fact]
    public void Each_tick_box_leaves_its_part_out()
    {
        var info = Info();
        var all = SharePicture.ContentFor(info, null, ShareTicks.All);
        Assert.NotEmpty(all.NameLines);
        Assert.Equal(new[] { "Printer", "Print time", "Filament used" }, all.Rows.Select(r => r.Label));
        Assert.Equal(3, all.Colours.Count);

        Assert.Empty(SharePicture.ContentFor(info, null, new ShareTicks(Name: false)).NameLines);
        Assert.DoesNotContain("Printer", SharePicture.ContentFor(info, null, new ShareTicks(Printer: false)).Rows.Select(r => r.Label));
        Assert.DoesNotContain("Print time", SharePicture.ContentFor(info, null, new ShareTicks(PrintTime: false)).Rows.Select(r => r.Label));
        Assert.DoesNotContain("Filament used", SharePicture.ContentFor(info, null, new ShareTicks(Filament: false)).Rows.Select(r => r.Label));
        Assert.Empty(SharePicture.ContentFor(info, null, new ShareTicks(Colours: false)).Colours);

        foreach (var ticks in new[]
                 {
                     new ShareTicks(Name: false), new ShareTicks(Printer: false), new ShareTicks(PrintTime: false),
                     new ShareTicks(Filament: false), new ShareTicks(Colours: false),
                     new ShareTicks(false, false, false, false, false),
                 })
            Assert.Equal((1080, 1350), Size(SharePicture.Render(info, null, ticks)));
    }

    [Fact]
    public void The_details_show_the_print_time_and_filament_used()
    {
        Assert.Equal("1 h 05 min", SharePicture.Duration(3900));
        Assert.Equal("13 min", SharePicture.Duration(13 * 60 + 20));
        Assert.Equal("45 s", SharePicture.Duration(45));
        var rows = SharePicture.ContentFor(Info(), null, ShareTicks.All).Rows.ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("Forge One", rows["Printer"]);
        Assert.Equal("1 h 05 min", rows["Print time"]);
        Assert.Equal("42 g", rows["Filament used"]);
    }

    string MakeProject(string json)
    {
        var folder = Path.Combine(_dir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "project.json"), json);
        return folder;
    }

    static ProjectInfo NewProject(string folder) => new()
    {
        Name = "Grips", Number = 3, Created = new DateTime(2026, 11, 1), Folder = folder,
        Plates = new() { new PlateInfo { Name = "Left", Gcode = @"gcode\Grips.gcode", Filaments = new() { new FilamentInfo { Tool = 0, Color = "#E53935" } } } },
        History = new()
        {
            new HistoryEntry { Date = new DateTime(2026, 12, 10, 14, 30, 0), Printer = "Forge One", Plate = 0, PrintSeconds = 3900, FilamentMm = 14000 },
            new HistoryEntry { Date = new DateTime(2026, 12, 12, 9, 15, 0), Printer = "Forge One", Plate = 0, PrintSeconds = 3700, FilamentMm = 13800 },
        },
    };

    [Fact]
    public void A_rating_is_kept_changed_and_cleared_in_project_json()
    {
        var folder = MakeProject(JsonSerializer.Serialize(NewProject("")));
        var p = ProjectStore.Load(folder)!;
        var h = p.History[0];
        Assert.Null(h.Rating);
        Assert.Equal(0, p.Rating);

        // Kept.
        ProjectStore.SetRating(p, h, 4, "Clean print, no stringing");
        var json = File.ReadAllText(Path.Combine(folder, "project.json"));
        Assert.Contains("\"Rating\": 4", json);
        Assert.Contains("\"RatingNote\": \"Clean print, no stringing\"", json);
        var kept = ProjectStore.Load(folder)!;
        Assert.Equal(4, kept.History[0].Rating);
        Assert.Equal("Clean print, no stringing", kept.History[0].RatingNote);
        Assert.Equal(4, kept.Rating);
        Assert.Null(kept.History[1].Rating);   // the other print has none

        // Changed, and the project's rating (latest rated print) follows it.
        ProjectStore.SetRating(kept, kept.History[0], 2, "Loose corners");
        var changed = ProjectStore.Load(folder)!;
        Assert.Equal(2, changed.History[0].Rating);
        Assert.Equal("Loose corners", changed.History[0].RatingNote);
        Assert.Equal(2, changed.Rating);

        // A newer rating wins for the Library sort.
        ProjectStore.SetRating(changed, changed.History[1], 5, null);
        Assert.Equal(5, ProjectStore.Load(folder)!.Rating);

        // Cleared: no stars, no note.
        var cleared = ProjectStore.Load(folder)!;
        ProjectStore.SetRating(cleared, cleared.History[1], null, "ignored");
        json = File.ReadAllText(Path.Combine(folder, "project.json"));
        var second = JsonNode.Parse(json)!["History"]!.AsArray()[1]!.AsObject();
        Assert.False(second.ContainsKey("Rating"));
        Assert.False(second.ContainsKey("RatingNote"));
        var back = ProjectStore.Load(folder)!;
        Assert.Null(back.History[1].Rating);
        Assert.Null(back.History[1].RatingNote);
        Assert.Equal(2, back.Rating);

        Assert.Throws<ArgumentOutOfRangeException>(() => ProjectStore.SetRating(back, back.History[0], 6, null));
    }

    [Fact]
    public void An_old_project_file_without_ratings_opens_as_before_and_an_old_app_does_not_lose_them_on_save()
    {
        // An old project.json: no Rating or RatingNote anywhere.
        var oldFolder = MakeProject("""
        {
          "Name": "Old Project",
          "Number": 9,
          "Created": "2026-01-02T03:04:05",
          "Plates": [ { "Name": "Only", "Gcode": "gcode\\Only.gcode" } ],
          "History": [ { "Date": "2026-01-05T10:00:00", "Printer": "Forge One", "Plate": 0, "PrintSeconds": 1200, "FilamentMm": 4000, "Gcode": "Only.gcode" } ]
        }
        """);
        var old = ProjectStore.Load(oldFolder)!;
        Assert.Equal("Old Project", old.Name);
        Assert.Single(old.History);
        Assert.Null(old.History[0].Rating);
        Assert.Equal(0, old.Rating);
        // The file is still readable and ratable.
        ProjectStore.SetRating(old, old.History[0], 3, "OK");
        Assert.Equal(3, ProjectStore.Load(oldFolder)!.History[0].Rating);

        // An older ForgeControl (before ratings) rewrites project.json from its own fields: the history loses
        // Rating / RatingNote, but it keeps a plate's Extra as it is. The rating must come back on load.
        var folder = Path.Combine(_dir, "oldapp");
        Directory.CreateDirectory(folder);
        var p = NewProject(folder);
        File.WriteAllText(Path.Combine(folder, "project.json"), JsonSerializer.Serialize(p));
        var loaded = ProjectStore.Load(folder)!;
        ProjectStore.SetRating(loaded, loaded.History[0], 5, "Great");

        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "project.json")))!.AsObject();
        foreach (var h in root["History"]!.AsArray())
        {
            h!.AsObject().Remove("Rating");
            h.AsObject().Remove("RatingNote");
        }
        File.WriteAllText(Path.Combine(folder, "project.json"), root.ToJsonString());
        Assert.DoesNotContain("\"Rating\"", File.ReadAllText(Path.Combine(folder, "project.json")));

        var restored = ProjectStore.Load(folder)!;
        Assert.Equal(5, restored.History[0].Rating);
        Assert.Equal("Great", restored.History[0].RatingNote);
        Assert.Equal(5, restored.Rating);
        Assert.Null(restored.History[1].Rating);
    }
}
