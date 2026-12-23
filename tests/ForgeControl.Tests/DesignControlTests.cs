using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

public class DesignControlTests
{
    [Fact]
    public void A_result_is_handed_back()
    {
        var (result, error) = DesignControl.Parse("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"features\":2}}");
        Assert.Null(error);
        Assert.Equal(2, (int)result!["features"]!);
    }

    [Fact]
    public void An_error_or_a_refusal_is_a_failure()
    {
        Assert.Equal("Design tab busy: a sketch is open", DesignControl.Parse("{\"id\":1,\"error\":{\"code\":-32002,\"message\":\"Design tab busy: a sketch is open\"}}").Error);
        Assert.Equal("fillet too big", DesignControl.Parse("{\"id\":1,\"result\":{\"ok\":false,\"error\":\"fillet too big\"}}").Error);
        Assert.NotNull(DesignControl.Parse("not json").Error);
    }

    /// <summary>
    /// Against a running ForgeControl Slicer (FORGECONTROL_DESIGN_PIPE = its pipe name; skipped without it): a plate with a
    /// hole, sent to Prepare, arrives there at its size.
    /// </summary>
    [Fact]
    public async Task A_designed_part_reaches_the_plate()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_DESIGN_PIPE") is not { Length: > 0 } pipe) return;
        var done = await DesignControl.RunAsync(
        [
            ("new_design", null),
            ("extrude", new JsonObject { ["width"] = 40, ["height"] = 20, ["distance"] = 5 }),
            ("hole", new JsonObject { ["diameter"] = 5, ["through"] = true, ["x"] = 10, ["y"] = 0 }),
            ("commit_to_plate", null),
        ], TimeSpan.FromSeconds(10), pipe: pipe);
        Assert.All(done, d => Assert.Null(d.Error));
        var size = done[^1].Result!["added"]![0]!["size_mm"]!.AsArray().Select(v => (double)v!).ToArray();
        Assert.Equal([40.0, 20.0, 5.0], size.Select(v => Math.Round(v, 2)));
    }

    /// <summary>The same, drawn: the plate and its hole as pictures (left in FORGECONTROL_DESIGN_PICTURES to look at).</summary>
    [Fact]
    public async Task A_designed_part_is_drawn()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_DESIGN_PIPE") is not { Length: > 0 } pipe) return;
        var folder = Environment.GetEnvironmentVariable("FORGECONTROL_DESIGN_PICTURES") ?? Directory.CreateTempSubdirectory("fc-design-").FullName;
        var done = await DesignControl.RunAsync(
        [
            ("new_design", null),
            ("extrude", new JsonObject { ["width"] = 40, ["height"] = 20, ["distance"] = 5 }),
            ("hole", new JsonObject { ["diameter"] = 5, ["through"] = true, ["x"] = 10, ["y"] = 0 }),
        ], TimeSpan.FromSeconds(60), pipe: pipe);
        Assert.All(done, d => Assert.Null(d.Error));
        Assert.Contains("40.0 × 20.0 × 5.0 mm, 1 body.\n", await DesignControl.PictureAsync(folder, null, TimeSpan.FromSeconds(10), pipe));
        Assert.Contains("close-up, 12 mm across", await DesignControl.PictureAsync(folder, new Sculpt.CloseUp(new Sculpt.V(10, 0, 5), 12, ""), TimeSpan.FromSeconds(10), pipe));
    }

    [Fact]
    public void Steps_not_run_after_a_failure_are_counted()
    {
        var done = new List<(string, JsonNode?, string?)> { ("extrude", new JsonObject { ["ok"] = true }, null), ("fillet", null, "fillet too big") };
        var text = DesignControl.Describe(done, 4);
        Assert.Contains("fillet FAILED: fillet too big", text);
        Assert.Contains("2 later step(s) not run", text);
    }
}
