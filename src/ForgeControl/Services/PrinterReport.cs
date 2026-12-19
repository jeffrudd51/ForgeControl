using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>One text file for a printer's tester: what Moonraker reports, with addresses, host names, serials and tokens left out.</summary>
public static class PrinterReport
{
    static readonly Regex Ipv4 = new(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", RegexOptions.Compiled);
    static readonly Regex Mac = new(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled);

    static bool IsPrivateKey(string key)
    {
        var k = key.ToLowerInvariant();
        return k.Contains("serial") || k == "mac" || k == "mac_address" || k == "macaddress" || k.Contains("mac_addr")
            || k == "hostname" || k == "host" || k.EndsWith("_host") || k.StartsWith("host_")
            || k.Contains("token") || k.Contains("password") || k.Contains("api_key") || k.Contains("apikey") || k.Contains("secret")
            || k.Contains("wifi") || k.Contains("ssid");
    }

    static JsonNode? Redact(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                var clean = new JsonObject();
                foreach (var (key, value) in o)
                    clean[key] = IsPrivateKey(key) ? JsonValue.Create("<removed>") : Redact(value);
                return clean;
            case JsonArray a:
                var arr = new JsonArray();
                foreach (var item in a) arr.Add(Redact(item));
                return arr;
            default:
                return node?.DeepClone();
        }
    }

    static string JsonText(JsonNode? node) =>
        Redact(node)?.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) ?? "(none)";

    static string? FindModel(JsonNode? node)
    {
        if (node is JsonObject o)
        {
            foreach (var (key, value) in o)
                if ((string.Equals(key, "model", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(key, "printer_model", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(key, "device_type", StringComparison.OrdinalIgnoreCase))
                    && value is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0)
                    return s;
            foreach (var (_, value) in o)
                if (FindModel(value) is { } found) return found;
        }
        else if (node is JsonArray a)
            foreach (var item in a)
                if (FindModel(item) is { } found) return found;
        return null;
    }

    static string? HostNameOf(params JsonNode?[] nodes)
    {
        foreach (var node in nodes)
        {
            if (node is JsonObject o && o["hostname"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0) return s;
            if (node is JsonObject outer && outer["system_info"] is JsonObject si
                && si["hostname"] is JsonValue sv && sv.TryGetValue<string>(out var s2) && s2.Length > 0) return s2;
        }
        return null;
    }

    /// <summary>Replaces addresses, MAC addresses, the host and the host name wherever they appear.</summary>
    public static string Scrub(string text, string? host = null, string? hostName = null)
    {
        if (!string.IsNullOrEmpty(host))
            text = Regex.Replace(text, Regex.Escape(host), "<host>", RegexOptions.IgnoreCase);
        if (!string.IsNullOrEmpty(hostName) && hostName.Length > 1)
            text = Regex.Replace(text, Regex.Escape(hostName), "<hostname>", RegexOptions.IgnoreCase);
        // Four dotted numbers are an address only from 10 up: firmware versions look the same ("2.7.3.5") and the
        // tester's report needs them. Every private, Tailscale and LAN range starts at 10 or above.
        text = Ipv4.Replace(text, m => int.Parse(m.Value.Split('.')[0]) >= 10 ? "<address>" : m.Value);
        text = Mac.Replace(text, "<mac>");
        return text;
    }

    /// <summary>The report text from the pieces Moonraker returned (pure, for tests).</summary>
    public static string Build(string kind, JsonNode? serverInfo, JsonNode? printerInfo, JsonNode? systemInfo,
        JsonNode? objectsList, JsonNode? objectsQuery, IEnumerable<string> console,
        string? host = null, string? hostName = null)
    {
        var model = FindModel(printerInfo) ?? FindModel(systemInfo) ?? FindModel(objectsQuery);
        var sb = new StringBuilder();
        sb.AppendLine("ForgeControl printer report");
        sb.AppendLine($"Printer kind: {PrinterKind.Label(kind)}");
        sb.AppendLine($"Model: {Scrub(model ?? "unknown", host, hostName)}");
        sb.AppendLine();

        void Section(string name, string body)
        {
            sb.AppendLine($"== {name} ==");
            sb.AppendLine(Scrub(body, host, hostName));
            sb.AppendLine();
        }

        Section("server.info", JsonText(serverInfo));
        Section("printer.info", JsonText(printerInfo));
        Section("machine.system_info", JsonText(systemInfo));
        Section("printer.objects.list", JsonText(objectsList));
        Section("printer.objects.query", JsonText(objectsQuery));

        sb.AppendLine("== console (last 100 lines) ==");
        foreach (var line in console.TakeLast(100)) sb.AppendLine(Scrub(line, host, hostName));
        return sb.ToString();
    }

    /// <summary>Collects what the printer reports now, without printing anything or changing its state.</summary>
    public static async Task<string> BuildAsync(ViewModels.PrinterViewModel p)
    {
        var mr = p.Moonraker;
        async Task<JsonNode?> Try(string method, JsonObject? args = null, int timeout = 25)
        {
            try { return await mr.CallAsync(method, args, timeout); }
            catch (Exception e) { return new JsonObject { ["error"] = e.Message }; }
        }

        var server = await Try("server.info", null, 10);
        var printer = await Try("printer.info", null, 10);
        var system = await Try("machine.system_info", null, 15);
        var list = await Try("printer.objects.list", null, 15);

        JsonNode? query = null;
        var names = (list?["objects"] as JsonArray)?.Select(o => o?.ToString() ?? "")
            .Where(o => o.Length > 0).ToList() ?? new();
        if (names.Count > 0)
        {
            var objects = new JsonObject();
            foreach (var name in names) objects[name] = null;
            query = await Try("printer.objects.query", new JsonObject { ["objects"] = objects }, 30);
        }

        var console = new List<string>();
        try
        {
            foreach (var (_, text, _) in await PrinterFiles.ConsoleBacklogAsync(mr, 100)) console.Add(text);
        }
        catch (Exception e) { console.Add("(couldn't read the console: " + e.Message + ")"); }

        var hostName = HostNameOf(printer, system);
        return Build(p.Config.Kind, server, printer, system, list, query, console, p.Host, hostName);
    }

    public static async Task<string> SaveAsync(ViewModels.PrinterViewModel p, string path)
    {
        var text = await BuildAsync(p);
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));
        return path;
    }
}
