using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// The picture-to-model tools run for real: the PC's own 3D generator draws a fox, makes the model twice (tries 2,
/// the best kept) and scales it. Only with FORGECONTROL_GEN_LIVE=1 (otherwise it is skipped). It writes to its own
/// throwaway profile, so no setting or Library of yours is touched. Takes about 6 minutes.
/// </summary>
public class GeneratorLiveTests
{
    [Fact]
    public void The_picture_tools_make_a_fox_twice_resize_it_and_keep_the_best_shape()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_GEN_LIVE") is not "1")
            return;   // xUnit 2 has no run-time skip: green here means "not run", not "the generator works".

        // Its own settings and Claude folder, so nothing of the real app is read or written. The profile is put back
        // afterwards, so a test that runs next in this process sees the usual one.
        var was = Environment.GetEnvironmentVariable("FORGECONTROL_PROFILE");
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", "generator-live");
        try
        {
            var lines = RunOnWindowThread(async () =>
            {
                var made = new List<string>();

                var picture = await Call("generate_picture", new JsonObject
                {
                    ["description"] = "a red fox sitting, tail curled round its feet, alert ears",
                    ["name"] = "fox live",
                    ["seed"] = 7,
                });
                made.Add(picture);
                var png = picture.Split('\n').First(l => l.StartsWith("Picture: ", StringComparison.Ordinal))[9..].Trim();

                var model = await Call("model_from_picture", new JsonObject
                {
                    ["picture"] = png,
                    ["name"] = "fox live",
                    ["height_mm"] = 60,
                    ["tries"] = 2,
                    ["colors"] = 1,
                });
                made.Add(model);

                var resized = await Call("resize_model", new JsonObject
                {
                    ["model"] = "fox live",
                    ["height_mm"] = 90,
                    ["colors"] = 1,
                });
                made.Add(resized);
                return made;
            });

            var all = string.Join("\n\n", lines);
            Console.WriteLine(all);
            Assert.DoesNotContain("is not done", lines[0]);
            Assert.Contains("Front outline match", lines[1]);
            Assert.Contains("to 90.0 mm tall", lines[2]);
            Assert.Contains("Saved", lines[2]);

            var designs = Path.Combine(ClaudeWorkspace.Folder, "designs");

            // The height asked, not the 2% the flat base takes off.
            var model = Sculpt.ReadStl(Path.Combine(designs, "fox_live.stl"));
            Assert.Equal(60, model.Max.Z - model.Min.Z, 0.1);
            Assert.Equal(0, model.Min.Z, 0.1);

            // The best of the tries is kept, and the other tries' files are gone.
            Assert.Empty(Directory.GetFiles(designs, "fox_live try *.stl"));
            var keptMatch = Regex.Match(lines[1], @"Front outline match (\d+)\s*%");
            Assert.True(keptMatch.Success, lines[1]);
            var kept = int.Parse(keptMatch.Groups[1].Value);
            var tries = Regex.Match(lines[1], @"Tries: (\d+)%, (\d+)%");
            Assert.True(tries.Success, lines[1]);
            Assert.Equal(Math.Max(int.Parse(tries.Groups[1].Value), int.Parse(tries.Groups[2].Value)), kept);

            // The resized file is the new height, on the bed, and keeps the picture's notes for another resize.
            var resized = Sculpt.ReadStl(Path.Combine(designs, "fox_live_90_mm.stl"));
            Assert.Equal(90, resized.Max.Z - resized.Min.Z, 0.1);
            Assert.Equal(0, resized.Min.Z, 0.1);
            var notes = JsonNode.Parse(File.ReadAllText(Path.Combine(designs, "fox_live_90_mm.json")))!.AsObject();
            Assert.True(File.Exists(notes["cutout"]!.ToString()));
        }
        finally { Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", was); }
    }

    static async Task<string> Call(string tool, JsonObject args)
    {
        var (text, error) = await ClaudeTools.CallAsync(tool, args);
        if (error) throw new Xunit.Sdk.XunitException($"{tool}: {text}");
        return text;
    }

    /// <summary>Runs on a window thread with an Application, as CallAsync needs (the app's printers live there).</summary>
    static T RunOnWindowThread<T>(Func<Task<T>> work)
    {
        T result = default!;
        Exception? failed = null;
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { result = await work(); }
                catch (Exception e) { failed = e; }
                finally { done.Set(); dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true, Name = "generator live test" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!done.Wait(TimeSpan.FromMinutes(15)))
            throw new Xunit.Sdk.XunitException("The picture tools did not finish in 15 minutes.");
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
        return result;
    }
}
