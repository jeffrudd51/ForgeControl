using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// The camera above a printer's plate, set by hand for a moment: the firmware lets a USB camera's exposure and the rest
/// be read and changed. The color card is read off the plate with it: plain settings, a few pictures from bright to
/// dark, then everything back as it was.
/// </summary>
public static class BedCamera
{
    /// <summary>In the camera's own steps of 0.1 ms, brightest first.</summary>
    static readonly int[] Exposures = [500, 250, 156, 80, 40, 20, 10];

    sealed record Control(string Name, int Value, int? Default);

    static async Task<JsonNode?> CallAsync(string page, string method, JsonObject args, CancellationToken ct)
    {
        using var body = new StringContent(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }.ToJsonString(), Encoding.UTF8, "application/json");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(8));
        using var answer = await MoonrakerClient.Http.PostAsync(page, body, cts.Token);
        answer.EnsureSuccessStatusCode();
        var said = JsonNode.Parse(await answer.Content.ReadAsStringAsync(cts.Token));
        if (said?["error"] is { } e) throw new InvalidOperationException($"The camera said no: {J.Str(e["message"])}");
        return said?["result"];
    }

    static Task SetAsync(string page, string name, int value, CancellationToken ct) =>
        CallAsync(page, "set", new JsonObject { ["controls"] = new JsonObject { [name] = value } }, ct);

    /// <summary>Reads the color card lying on the plate. <paramref name="camera"/>: the camera's address, such as http://printer/webcam2.</summary>
    public static async Task<ColorCard.Reading> ReadCardAsync(string camera, CancellationToken ct = default, int settleMs = 1200)
    {
        var page = camera + "/control";
        List<Control> was;
        try
        {
            was = ((await CallAsync(page, "list", [], ct))?["controls"] as JsonArray ?? [])
                .Where(c => J.Num(c?["value"]) != null)
                .Select(c => new Control(J.Str(c!["name"]) ?? "", (int)J.Num(c["value"])!.Value, (int?)J.Num(c["default"]))).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException && !ct.IsCancellationRequested) { was = []; }
        Control? Of(string name) => was.FirstOrDefault(c => c.Name == name);
        if (Of("auto_exposure") == null || Of("exposure_time_absolute") == null)
            throw new InvalidOperationException("This camera's brightness can't be set from here. Take a photo of the card and choose it instead.");

        // By hand first: the camera only takes an exposure of its own then.
        var plain = new List<(string Name, int Value)> { ("auto_exposure", 1) };
        if (Of("gain") != null) plain.Add(("gain", 0));
        // Lifted shadows or strong colors would change what the patches say.
        foreach (var name in new[] { "brightness", "contrast", "saturation", "backlight_compensation" })
            if (Of(name)?.Default is int d) plain.Add((name, d));

        ColorCard.Reading? best = null;
        Exception? unseen = null, unread = null;
        var file = Path.Combine(Path.GetTempPath(), $"color-card-{Guid.NewGuid():N}.jpg");
        try
        {
            foreach (var (name, value) in plain) await SetAsync(page, name, value, ct);
            foreach (var exposure in Exposures)
            {
                await SetAsync(page, "exposure_time_absolute", exposure, ct);
                await Task.Delay(settleMs, ct);
                await File.WriteAllBytesAsync(file, await MoonrakerClient.Http.GetByteArrayAsync(camera + "/snapshot.jpg", ct), ct);
                try
                {
                    var r = await Task.Run(() => ColorCard.Read(file, false), ct);
                    if (best == null || r.Off < best.Off) best = r;
                }
                catch (ColorCard.UnseenException e) { unseen = e; }
                catch (InvalidOperationException e) { unread = e; }
            }
        }
        finally
        {
            // What was set by hand goes back first, the switch to automatic last.
            foreach (var name in plain.Select(p => p.Name).Append("exposure_time_absolute").Reverse())
                try { await SetAsync(page, name, Of(name)!.Value, CancellationToken.None); }
                catch (Exception e) { Log.Warn($"Plate camera: {name} wasn't put back: {e.Message}"); }
            try { File.Delete(file); } catch (IOException) { }
        }
        if (best != null) return best;
        if (unread != null) throw unread;
        throw new InvalidOperationException("The camera doesn't see the whole card. It has to lie on the plate with nothing over it: check that the toolhead isn't in the way.", unseen);
    }
}
