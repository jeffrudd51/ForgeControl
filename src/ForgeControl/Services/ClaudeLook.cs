using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>One question to Claude Code about some pictures, answered in one go: no tools, no settings, nothing kept.</summary>
public static class ClaudeLook
{
    /// <summary>The longest side of a picture sent, in pixels.</summary>
    const int Longest = 1568;

    public static async Task<string> AskAsync(string system, string question, IReadOnlyList<byte[]> pictures, CancellationToken ct = default)
    {
        var exe = ClaudeSession.FindClaude() ?? throw new FileNotFoundException("Claude Code isn't installed on this PC.");
        var folder = Path.Combine(AppSettings.LocalFolder, "claude-look");
        Directory.CreateDirectory(folder);
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--tools", "", "--strict-mcp-config",
                                  "--setting-sources", "", "--no-session-persistence", "--model", "sonnet", "--system-prompt", system })
            psi.ArgumentList.Add(a);

        var content = new JsonArray();
        foreach (var p in pictures)
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(Smaller(p)) },
            });
        content.Add(new JsonObject { ["type"] = "text", ["text"] = question });
        var message = new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = content } };

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Claude didn't start.");
        try
        {
            var error = proc.StandardError.ReadToEndAsync(limit.Token);
            var output = proc.StandardOutput.ReadToEndAsync(limit.Token);
            await proc.StandardInput.WriteLineAsync(message.ToJsonString().AsMemory(), limit.Token);
            proc.StandardInput.Close();
            foreach (var line in (await output).Split('\n'))
            {
                JsonObject? o;
                try { o = JsonNode.Parse(line) as JsonObject; } catch { continue; }
                if (o?["type"]?.ToString() != "result") continue;
                var text = o["result"]?.ToString() ?? "";
                if (o["is_error"] is JsonValue v && v.TryGetValue<bool>(out var bad) && bad) throw new InvalidOperationException(text.Length > 0 ? text : "Claude couldn't answer.");
                return text;
            }
            throw new InvalidOperationException((await error).Trim() is { Length: > 0 } e ? e : "Claude gave no answer.");
        }
        finally { try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { } }
    }

    /// <summary>The picture as a JPEG no longer than Claude looks at; as it is when it can't be read.</summary>
    static byte[] Smaller(byte[] picture)
    {
        try
        {
            using var from = new MemoryStream(picture);
            BitmapSource b = BitmapFrame.Create(from, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var k = (double)Longest / Math.Max(b.PixelWidth, b.PixelHeight);
            if (k < 1) b = new TransformedBitmap(b, new System.Windows.Media.ScaleTransform(k, k));
            var jpg = new JpegBitmapEncoder { QualityLevel = 88 };
            jpg.Frames.Add(BitmapFrame.Create(b));
            using var to = new MemoryStream();
            jpg.Save(to);
            return to.ToArray();
        }
        catch { return picture; }
    }
}
