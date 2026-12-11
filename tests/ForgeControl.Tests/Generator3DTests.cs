using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

public class Generator3DTests
{
    [Fact]
    public void The_biggest_graphics_card_is_found()
    {
        var card = Generator3D.ParseCards("NVIDIA GeForce RTX 5060 Laptop GPU, 8151\nNVIDIA T400, 2048\n");
        Assert.Equal("NVIDIA GeForce RTX 5060 Laptop GPU", card!.Name);
        Assert.InRange(card.VramGb, 7.9, 8.0);
        Assert.Null(Generator3D.ParseCards(""));
        Assert.Null(Generator3D.ParseCards("No devices were found"));
    }

    [Fact]
    public void It_says_why_a_PC_can_not_run_it()
    {
        Assert.Contains("NVIDIA", Generator3D.CannotRun(null));
        Assert.Contains("8 GB", Generator3D.CannotRun(new Generator3D.Card("NVIDIA GeForce GTX 1650", 4)));
        Assert.Null(Generator3D.CannotRun(new Generator3D.Card("NVIDIA GeForce RTX 5060 Laptop GPU", 7.96)));
    }

    [Fact]
    public async Task Without_a_set_up_generator_it_refuses_and_never_goes_elsewhere()
    {
        if (Generator3D.Ready) return;   // set up on this PC: nothing to refuse
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Generator3D.PictureAsync("a fox", Path.GetTempFileName(), 1));
        Assert.Contains("this PC", e.Message);
        Assert.Contains("sculpt", e.Message);
    }

    [Fact]
    public void The_script_is_inside_the_app()
    {
        using var s = typeof(Generator3D).Assembly.GetManifestResourceStream("forge_generate.py");
        Assert.NotNull(s);
        var text = new StreamReader(s!).ReadToEnd();
        Assert.Contains("Hunyuan3DDiTFlowMatchingPipeline", text);
        Assert.Contains("def shape(", text);
        Assert.Contains("StableDiffusionXLImg2ImgPipeline", text);   // a refine keeps the old picture
    }

    /// <summary>Runs the real setup on this PC (a 15 GB download). Only with FORGECONTROL_GENERATOR_SETUP=1.</summary>
    [Fact]
    public async Task Live_setup()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_GENERATOR_SETUP") != "1") return;
        Generator3D.SetupProgress += s => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss ") + s);
        await Generator3D.StartSetup();
        Assert.True(Generator3D.Ready);
    }

    /// <summary>Makes a picture and a model with the set-up generator. Only with FORGECONTROL_GENERATOR_RUN=folder.</summary>
    [Fact]
    public async Task Live_picture_and_model()
    {
        var dir = Environment.GetEnvironmentVariable("FORGECONTROL_GENERATOR_RUN");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var png = Path.Combine(dir, "fox.png");
        var (_, secs) = await Generator3D.PictureAsync("a red fox sitting, tail wrapped around its paws", png, 7);
        Console.WriteLine($"picture {secs:0} s");
        var made = await Generator3D.ModelAsync(png, Path.Combine(dir, "fox.stl"), 60, 7, true);
        Console.WriteLine($"model {made.Seconds:0} s, {made.Triangles} triangles, watertight {made.Watertight}");
        Sculpt.Picture(made.Stl, Path.Combine(dir, "fox-preview.png"));
    }

    [Fact]
    public void An_stl_reads_back_joined_up()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gen-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":8}]""")!, 0, true, 0.4));
            var stl = Path.Combine(dir, "ball.stl");
            Sculpt.WriteStl(made, stl, "ball");
            var mesh = Sculpt.Picture(stl, Path.Combine(dir, "ball.png"));
            Assert.Equal(made.Triangles.Count, mesh.Triangles.Count);
            Assert.Single(mesh.Pieces());   // the corners were joined, so it's one closed piece
            Assert.InRange(mesh.Volume, made.Volume * 0.999, made.Volume * 1.001);
            Assert.True(new FileInfo(Path.Combine(dir, "ball.png")).Length > 1000);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
