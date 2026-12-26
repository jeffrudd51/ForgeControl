using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// Phone alerts through ntfy (ntfy.sh, or your own ntfy server): the same alerts as this PC's cards, pushed to the
/// ntfy app on your phones. Only the server, or a single PC, sends them, since it's the one that stays on, so a phone
/// never gets the same alert from several PCs. The topic is long and random: on ntfy.sh anyone who knows it could read
/// the alerts, so it's never written to the log or the diagnostics.
/// </summary>
public static class PhoneAlerts
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Does this PC send phone alerts? (Turned on, a topic made, and not a client.)</summary>
    public static bool Active(AppSettings s) =>
        s.Notifications.Phone && !s.IsClient && !string.IsNullOrWhiteSpace(s.Notifications.PhoneTopic) && ServerUri(s) != null;

    /// <summary>A new topic: "forgecontrol-" and 24 random letters and digits (ntfy topics allow up to 64).</summary>
    public static string NewTopic()
    {
        const string chars = "abcdefghijkmnpqrstuvwxyz23456789";
        return "forgecontrol-" + new string(RandomNumberGenerator.GetBytes(24).Select(b => chars[b % chars.Length]).ToArray());
    }

    /// <summary>The ntfy server's address without a trailing slash, or null when it isn't a usable http(s) address.</summary>
    public static Uri? ServerUri(AppSettings s)
    {
        var raw = (s.Notifications.PhoneServer ?? "").Trim().TrimEnd('/');
        if (raw.Length == 0) raw = "https://ntfy.sh";
        if (!raw.Contains("://")) raw = "https://" + raw;
        return Uri.TryCreate(raw, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http") ? u : null;
    }

    /// <summary>"ntfy.sh" (or your server's host): what people pick in the ntfy app.</summary>
    public static string ServerName(AppSettings s) => ServerUri(s)?.Authority ?? "ntfy.sh";

    /// <summary>The link that subscribes the ntfy app on Android ("ntfy://ntfy.sh/topic").</summary>
    public static string? SubscribeLink(AppSettings s)
    {
        if (!Active(s)) return null;
        var u = ServerUri(s)!;
        return $"ntfy://{u.Authority}/{s.Notifications.PhoneTopic}?display=ForgeControl" + (u.Scheme == "http" ? "&secure=false" : "");
    }

    /// <summary>Pushes an alert if phone alerts are on and that kind of alert is turned on. Never throws.</summary>
    public static async Task SendAsync(PrinterAlert a, AppSettings s)
    {
        if (!Active(s) || !Notifier.IsOn(s.Notifications, a.Kind)) return;
        try
        {
            string? snapshot = null;
            if (s.Notifications.PhoneSnapshots && a.Kind != AlertKind.Offline) snapshot = await a.Printer.SaveSnapshotAsync(finished: a.Kind is AlertKind.Finished or AlertKind.PlateDone);
            var quiet = s.Notifications.InQuietHours(DateTime.Now);
            var priority = quiet ? 2 : Urgent(a) ? 4 : 3;
            await PostAsync(s, a.Title, a.Body, Tags(a.Kind), priority, snapshot);
        }
        catch (Exception e) { Log.Warn($"Phone alert \"{a.Title}\" wasn't sent: {e.Message}"); }
    }

    /// <summary>Settings → Send a test: throws with the reason when it can't be sent.</summary>
    public static Task SendTestAsync(AppSettings s) =>
        PostAsync(s, "ForgeControl test alert", $"Phone alerts from {Environment.MachineName} are working.", "bell", 3, null);

    static bool Urgent(PrinterAlert a) =>
        a.Kind is AlertKind.Failed or AlertKind.Problem or AlertKind.Paused
        || a.Kind == AlertKind.Offline && !a.Title.Contains("back online", StringComparison.OrdinalIgnoreCase);

    /// <summary>ntfy turns these short codes into emoji in front of the title.</summary>
    static string Tags(AlertKind k) => k switch
    {
        AlertKind.Finished or AlertKind.PlateDone => "white_check_mark",
        AlertKind.Failed => "x",
        AlertKind.Cancelled => "no_entry_sign",
        AlertKind.Paused => "pause_button",
        AlertKind.Problem or AlertKind.FirstLayerProblem => "warning",
        AlertKind.Offline => "electric_plug",
        AlertKind.FirstLayer => "eyes",
        _ => "bell",
    };

    static async Task PostAsync(AppSettings s, string title, string body, string tags, int priority, string? snapshot)
    {
        var server = ServerUri(s) ?? throw new InvalidOperationException("The ntfy server address isn't a web address.");
        var topic = s.Notifications.PhoneTopic ?? throw new InvalidOperationException("Phone alerts aren't set up yet.");
        HttpResponseMessage r;
        if (snapshot != null && File.Exists(snapshot) && new FileInfo(snapshot).Length < 2_000_000)
        {
            // A picture goes as the body; the text then travels in headers, which must be ASCII (RFC 2047 for the rest).
            using var req = new HttpRequestMessage(HttpMethod.Put, new Uri(server.AbsoluteUri.TrimEnd('/') + "/" + topic));
            req.Content = new ByteArrayContent(await File.ReadAllBytesAsync(snapshot));
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            req.Headers.Add("X-Filename", "snapshot.jpg");
            req.Headers.Add("X-Title", Header(title));
            req.Headers.Add("X-Message", Header(body));
            req.Headers.Add("X-Tags", tags);
            req.Headers.Add("X-Priority", priority.ToString());
            r = await Http.SendAsync(req);
        }
        else
        {
            // Text only: JSON publishing carries any characters as they are.
            var json = new JsonObject
            {
                ["topic"] = topic, ["title"] = title, ["message"] = body,
                ["tags"] = new JsonArray(tags.Split(',').Select(t => (JsonNode?)t).ToArray()), ["priority"] = priority,
            };
            r = await Http.PostAsync(server, new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json"));
        }
        using (r)
            if (!r.IsSuccessStatusCode)
                throw new InvalidOperationException($"{server.Authority} answered {(int)r.StatusCode}" +
                                                    ((int)r.StatusCode == 429 ? " (too many alerts today)" : "") + ".");
    }

    /// <summary>A header value: as it is when plain ASCII, else RFC 2047 encoded (ntfy decodes it).</summary>
    public static string Header(string text)
    {
        var flat = text.Replace('\n', ' ').Replace('\r', ' ');
        return flat.All(c => c >= 32 && c < 127) ? flat : $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(flat))}?=";
    }
}
