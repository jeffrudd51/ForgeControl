using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Asks the real Claude about saved camera pictures. Runs only with FORGECONTROL_LOOK_PICTURES="file=verdict|file=verdict".</summary>
public class FirstLayerLiveTests
{
    [Fact]
    public async Task Claude_tells_a_bad_first_layer_from_a_good_one()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_LOOK_PICTURES") is not { Length: > 0 } list) return;
        await Task.WhenAll(list.Split('|').Select(async x =>
        {
            var (file, want) = (x[..x.LastIndexOf('=')], x[(x.LastIndexOf('=') + 1)..]);
            var (verdict, why) = FirstLayerCheck.Read(await ClaudeLook.AskAsync(FirstLayerCheck.Prompt, "Check this first layer.", [await File.ReadAllBytesAsync(file)]));
            Assert.True(verdict.ToString().Equals(want, StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(file)}: {verdict} ({why})");
        }));
    }
}
