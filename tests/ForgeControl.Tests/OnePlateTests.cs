using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class OnePlateTests
{
    static void Check(double bed, IReadOnlyList<(double W, double D, bool MayTurn)> sizes, List<OnePlate.Spot> spots)
    {
        var boxes = sizes.Zip(spots, (s, p) => (p.X, p.Y, W: p.Turned ? s.D : s.W, D: p.Turned ? s.W : s.D)).ToList();
        Assert.All(boxes, b => Assert.True(b.X >= 1 && b.Y >= 1 && b.X + b.W <= bed - 1 && b.Y + b.D <= bed - 1));
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i], boxes[j]);
                Assert.True(a.X + a.W + 5.99 <= b.X || b.X + b.W + 5.99 <= a.X || a.Y + a.D + 5.99 <= b.Y || b.Y + b.D + 5.99 <= a.Y, $"{i} and {j} are too close");
            }
        Assert.All(sizes.Zip(spots), x => Assert.True(x.First.MayTurn || !x.Second.Turned));
    }

    [Theory]
    [InlineData(68, 127, 77, 58)]    // a 120 mm phone photo with its stand's strip
    [InlineData(56, 106, 66, 59)]
    [InlineData(100, 75, 110, 50)]
    public void The_picture_is_in_the_middle_of_the_plate_with_the_rest_round_it(double w, double d, double standW, double standD)
    {
        var sizes = new List<(double, double, bool)> { (w, d, false), (standW, standD, true), OnePlate.TowerSize(30, 5, true, 1) };
        var spots = OnePlate.Pack(270, 270, sizes)!;
        Check(270, sizes, spots);
        Assert.Equal((135.0, 135.0), (Math.Round(spots[0].X + w / 2, 6), Math.Round(spots[0].Y + d / 2, 6)));
    }

    [Fact]
    public void Too_big_to_go_round_it_the_group_is_in_the_middle()
    {
        var sizes = new List<(double, double, bool)> { (200, 142, false), (210, 57, true), OnePlate.TowerSize(30, 5, true, 1) };
        var spots = OnePlate.Pack(271, 271, sizes)!;
        var boxes = sizes.Zip(spots, (s, p) => (p.X, p.Y, W: p.Turned ? s.Item2 : s.Item1, D: p.Turned ? s.Item1 : s.Item2)).ToList();
        Assert.Equal(135.5, (boxes.Min(b => b.X) + boxes.Max(b => b.X + b.W)) / 2, 6);
        Assert.Equal(135.5, (boxes.Min(b => b.Y) + boxes.Max(b => b.Y + b.D)) / 2, 6);
    }

    [Theory]
    [InlineData(200, 142, 210, 57)]   // a wide panel and its stand
    [InlineData(133, 208, 143, 57)]   // a tall one: the stand has to turn
    [InlineData(100, 75, 110, 50)]
    public void A_panel_its_stand_and_the_tower_share_the_bed(double w, double d, double standW, double standD)
    {
        var sizes = new List<(double, double, bool)> { (w, d, false), (standW, standD, true), OnePlate.TowerSize(30, 5, true, 1) };
        var spots = OnePlate.Pack(271, 271, sizes);
        Assert.NotNull(spots);
        Check(271, sizes, spots);
    }

    [Fact]
    public void Too_much_for_one_plate_is_said() =>
        Assert.Null(OnePlate.Pack(270, 270, [(220, 220, false), (220, 70, true), (40, 70, false)]));

    [Fact]
    public void Many_small_ones_fit_too()
    {
        var sizes = Enumerable.Repeat((40.0, 40.0, true), 20).ToList();
        Check(270, sizes, OnePlate.Pack(270, 270, sizes)!);
    }

    /// <summary>A project of flat boxes on one plate: each object's id, name, corner and size.</summary>
    static string Project(params (int Id, string Name, double X, double Y, double W, double D)[] boxes)
    {
        var file = Path.Combine(Path.GetTempPath(), $"oneplate-{Guid.NewGuid():N}.3mf");
        static string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create);
        void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
        Add("3D/3dmodel.model", "<model><resources>" + string.Concat(boxes.Select(b =>
            $"<object id=\"{b.Id}\"><mesh><vertices><vertex x=\"0\" y=\"0\" z=\"0\" /><vertex x=\"{N(b.W)}\" y=\"{N(b.D)}\" z=\"2\" /></vertices></mesh></object>"))
            + "</resources><build>" + string.Concat(boxes.Select(b => $"<item objectid=\"{b.Id}\" transform=\"1 0 0 0 1 0 0 0 1 {N(b.X)} {N(b.Y)} 0\" />")) + "</build></model>");
        Add("Metadata/model_settings.config", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><config>"
            + string.Concat(boxes.Select(b => $"<object id=\"{b.Id}\"><metadata key=\"name\" value=\"{b.Name}.stl\" /></object>"))
            + "<plate><metadata key=\"plater_id\" value=\"1\" />"
            + string.Concat(boxes.Select(b => $"<model_instance><metadata key=\"object_id\" value=\"{b.Id}\" /></model_instance>")) + "</plate></config>");
        Add("Metadata/project_settings.config", "{\"filament_settings_id\":[\"a\",\"b\"],\"prime_tower_width\":\"30\"}");
        return file;
    }

    static readonly System.Text.Json.Nodes.JsonObject Bed270 = new()
    { ["printable_area"] = new System.Text.Json.Nodes.JsonArray("0x0", "270x0", "270x270", "0x270") };

    [Fact]
    public void A_stand_under_the_panels_tab_is_found_and_moved_clear()
    {
        var file = Project((2, "panel", 150, 107, 56, 109), (8, "stand", 140, 55, 66, 59));
        try
        {
            Assert.Equal(["8", "2"], OnePlate.Touching(file, Bed270));
            Assert.True(OnePlate.Fit(file, Bed270));
            Assert.Empty(OnePlate.Touching(file, Bed270));
            Assert.Empty(OnePlate.OnOtherPlates(file));
            // The picture is in the middle of the plate.
            using var zip = System.IO.Compression.ZipFile.OpenRead(file);
            var o = ProjectConverter.PlateObjects(zip, 0, (0, 0, 270, 270)).Single(x => x.Id == "2");
            Assert.Equal((135.0, 135.0), (Math.Round((o.X0 + o.X1) / 2, 3), Math.Round((o.Y0 + o.Y1) / 2, 3)));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Parts_apart_are_left_where_they_are_and_one_over_the_edge_is_found()
    {
        var file = Project((2, "panel", 10, 10, 56, 109), (8, "stand", 100, 10, 66, 59));
        var over = Project((2, "panel", 250, 10, 56, 109));
        try
        {
            Assert.Empty(OnePlate.Touching(file, Bed270));
            Assert.Equal(["2"], OnePlate.Touching(over, Bed270));
        }
        finally { File.Delete(file); File.Delete(over); }
    }

    [Fact]
    public void Tiles_that_leave_no_room_for_the_tower_are_dealt_over_plates()
    {
        // Four of 126 fill the bed; the slicer lays them on one plate, and the prime tower has nowhere to go.
        var file = Project((2, "a", 6, 6, 126, 126), (4, "b", 138, 6, 126, 126), (6, "c", 6, 138, 126, 126), (8, "d", 138, 138, 126, 126));
        var fits = Project((2, "a", 6, 6, 80, 80), (4, "b", 92, 6, 80, 80), (6, "c", 6, 92, 80, 80));
        try
        {
            Assert.True(OnePlate.Spread(file, Bed270));
            Assert.Equal(["d"], OnePlate.OnOtherPlates(file));
            Assert.Empty(OnePlate.Touching(file, Bed270));
            using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
            {
                Assert.Equal(3, ProjectConverter.PlateObjects(zip, 0, (0, 0, 270, 270)).Count);
                var last = Assert.Single(ProjectConverter.PlateObjects(zip, 1, (0, 0, 270, 270)));
                Assert.True(last.X0 >= 1 && last.Y0 >= 1 && last.X1 <= 269 && last.Y1 <= 269);
                // Each plate has a place of its own for the tower.
                Assert.Equal(2, ProjectConverter.Arr(ProjectConverter.ReadJson(zip, "Metadata/project_settings.config")!["wipe_tower_x"]).Count);
            }
            Assert.False(OnePlate.Spread(fits, Bed270));
        }
        finally { File.Delete(file); File.Delete(fits); }
    }

    [Fact]
    public void A_stand_with_no_room_goes_to_a_second_plate_and_is_named()
    {
        var file = Project((2, "panel", 10, 60, 245, 155), (8, "stand", 10, 10, 230, 57));
        try
        {
            Assert.Equal("8", OnePlate.Touching(file, Bed270)[0]);
            Assert.False(OnePlate.Fit(file, Bed270));
            Assert.True(OnePlate.SetAside(file, Bed270, "8"));
            Assert.Equal(["stand"], OnePlate.OnOtherPlates(file));
            Assert.Empty(OnePlate.Touching(file, Bed270));
            using var zip = System.IO.Compression.ZipFile.OpenRead(file);
            var aside = Assert.Single(ProjectConverter.PlateObjects(zip, 1, (0, 0, 270, 270)));
            Assert.Equal((20, 106.5, 250, 163.5), (aside.X0, aside.Y0, aside.X1, aside.Y1));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void The_note_names_what_was_left_out()
    {
        var made = new GeneratedPrint("Photo", "", "", 1, 1);
        Assert.Equal("", made.LeftOutNote);
        Assert.StartsWith(" Not in this print: stand.", (made with { LeftOut = ["stand"] }).LeftOutNote);
    }
}
