using System.IO;
using System.Text;
using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// The real Claude, given a photo and a question as the panel gives them (skipped unless FORGECONTROL_PHOTO_LIVE names a
/// photo): what it did and said goes to FORGECONTROL_PHOTO_OUT. A profile of its own, no printers.
/// </summary>
public class PhotoLiveTests
{
    [Fact]
    public async Task Claude_measures_a_part_from_its_photo()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_PHOTO_LIVE") is not { Length: > 0 } photo) return;
        var log = new StringBuilder();
        var over = new TaskCompletionSource();
        var pictures = 0;
        var was = Environment.GetEnvironmentVariable("FORGECONTROL_PROFILE");
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", "photo-live");
        ClaudeSession? session = null;
        try
        {
            PrinterCardUiTests.UiHost.Run(() =>
            {
                var settings = new AppSettings();
                var mcp = ClaudeWorkspace.Prepare(settings);
                session = new ClaudeSession();
                session.Text += t => log.AppendLine("CLAUDE: " + t);
                session.ToolUse += (_, name, input) => log.AppendLine($"TOOL {name} {input.ToJsonString()}");
                session.ToolResult += (_, text, error) => { if (ClaudePanel.PreviewIn(text) != null) pictures++; log.AppendLine($"  {(error ? "ERROR " : "")}{text}"); };
                session.PermissionAsked += (id, _, input, _) => session!.Answer(id, false, input);
                session.TurnEnded += _ => over.TrySetResult();
                session.Exited += why => { log.AppendLine("STOPPED " + why); over.TrySetResult(); };
                session.Start(ClaudeWorkspace.Folder, ClaudeWorkspace.SystemPrompt, mcp, [], null, "opus", "medium", true, ClaudeWorkspace.WritePermissions(settings));
                session.Send(ClaudePanel.WithPhotos(Environment.GetEnvironmentVariable("FORGECONTROL_PHOTO_ASK")!, [Photos.Keep(photo)]));
            });
            await Task.WhenAny(over.Task, Task.Delay(TimeSpan.FromMinutes(8)));
        }
        finally
        {
            PrinterCardUiTests.UiHost.Run(() => session?.Dispose());
            Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", was);
            File.WriteAllText(Environment.GetEnvironmentVariable("FORGECONTROL_PHOTO_OUT")!, log.ToString());
        }
        Assert.True(over.Task.IsCompletedSuccessfully);
        Assert.True(pictures >= 2, "It answered without looking closer or measuring.");
    }
}
