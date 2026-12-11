using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// The picture-to-model tools run for real: the PC's own 3D generator draws a fox, makes the model twice (tries 2,
/// the best kept) and scales it. Only with FORGECONTROL_GEN_LIVE=1. It writes to its own throwaway profile, so no
/// setting or Library of yours is touched. Takes about 6 minutes.
/// </summary>
public class GeneratorLiveTests
{
    [Fact]
    public void The_picture_tools_make_a_fox_twice_resize_it_and_keep_the_best_shape()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_GEN_LIVE") is not "1") return;

        // Its own settings and Claude folder, so nothing of the real app is read or written.
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", "generator-live");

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

        // The file itself is the new height, on the bed.
        var resized = Sculpt.ReadStl(Path.Combine(ClaudeWorkspace.Folder, "designs", "fox_live 90 mm.stl"));
        Assert.Equal(90, resized.Max.Z - resized.Min.Z, 0.1);
        Assert.Equal(0, resized.Min.Z, 0.1);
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
        done.Wait(TimeSpan.FromMinutes(15));
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
        return result;
    }
}
