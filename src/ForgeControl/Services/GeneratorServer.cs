using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// The 3D generator on another PC or the NAS (the forge-generator app): it leaves this PC's graphics card free, and it
/// can take several views of the same thing. The address and the token are kept in Settings; the token is
/// encrypted with Windows DPAPI for this user and is never written in plain text, logged or shown again.
/// </summary>
public static class GeneratorServer
{
    public const string ThisPc = "pc";
    public const string OnServer = "server";
    public const string DefaultAddress = "";  // no server until one is entered

    /// <summary>One job runs at a time and takes 1–4 minutes: wait at most ten.</summary>
    static readonly TimeSpan ShapeTimeout = TimeSpan.FromMinutes(10);

    // ---- settings ---------------------------------------------------------------------------------

    /// <summary>The server's address and its token, ready to use.</summary>
    public sealed record Config(string Address, string Token)
    {
        /// <summary>Why this server can't be used yet, or null.</summary>
        public string? Problem =>
            Address.Length == 0 ? "The server's address isn't set (⚙ Settings → Claude → 3D generator)."
            : Token.Length == 0 ? "The server's token isn't saved yet (⚙ Settings → Claude → 3D generator)."
            : null;
    }

    public static bool Chosen(AppSettings s) => string.Equals(s.GeneratorOn, OnServer, StringComparison.OrdinalIgnoreCase);

    public static Config For(AppSettings s) => new(Normalize(s.GeneratorServer), Token(s));

    /// <summary>The address with http:// and no trailing slash; "" when empty.</summary>
    public static string Normalize(string? address)
    {
        var a = (address ?? "").Trim().TrimEnd('/');
        if (a.Length == 0) return "";
        return a.Contains("://", StringComparison.Ordinal) ? a : "http://" + a;
    }

    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ForgeControl 3D generator token");

    /// <summary>The token, decrypted for this Windows user; "" when none is saved or it can't be read.</summary>
    public static string Token(AppSettings s) => Unprotect(s.GeneratorToken);

    public static bool HasToken(AppSettings s) => Token(s).Length > 0;

    /// <summary>Saves the token encrypted. An empty token clears it.</summary>
    public static void SaveToken(AppSettings s, string? token)
    {
        var t = (token ?? "").Trim();
        s.GeneratorToken = t.Length == 0 ? null : Protect(t);
    }

    /// <summary>DPAPI, this Windows user: the saved text is useless to anyone else and to a copied settings.json.</summary>
    public static string Protect(string token) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));

    public static string Unprotect(string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved)) return "";
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception e)
        {
            Log.Warn("3D generator: the saved server token can't be read; set it again in Settings", e);
            return "";
        }
    }

    // ---- health -----------------------------------------------------------------------------------

    public sealed record Health(bool Ok, string? Gpu, double VramGb, double VramFreeGb, bool Busy, string? Loaded, string? Error);

    /// <summary>GET /health: the card, its memory and whether a job runs now. No token is needed.</summary>
    public static async Task<Health> HealthAsync(string address, CancellationToken ct = default)
    {
        var at = Normalize(address);
        if (at.Length == 0) throw new InvalidOperationException("The server's address isn't set.");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        string text;
        try { text = await http.GetStringAsync(at + "/health", ct); }
        catch (HttpRequestException e) { throw new InvalidOperationException($"No answer from {at}: {e.Message}"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"No answer from {at} in 20 seconds."); }
        JsonObject answer;
        try { answer = JsonNode.Parse(text) as JsonObject ?? throw new FormatException(); }
        catch { throw new InvalidOperationException($"The answer from {at} wasn't the generator's."); }
        double Num(string key) => answer[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : 0;
        return new Health(answer["ok"]?.GetValue<bool>() == true, answer["gpu"]?.ToString(),
            Num("vram_gb"), Num("vram_free_gb"), answer["busy"]?.GetValue<bool>() == true,
            answer["loaded"]?.ToString(), answer["error"]?.ToString());
    }

    /// <summary>
    /// Whether the server takes this token. /health asks for none, so a missing or wrong one would only show when a model
    /// is made: this sends an empty job, which the server refuses either way, with 401 only when the token is wrong.
    /// </summary>
    public static async Task<bool> TokenAcceptedAsync(Config config, CancellationToken ct = default)
    {
        if (config.Problem != null) return false;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        using var request = new HttpRequestMessage(HttpMethod.Post, config.Address + "/shape") { Content = new ByteArrayContent([]) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.Token);
        try
        {
            using var response = await http.SendAsync(request, ct);
            return response.StatusCode != System.Net.HttpStatusCode.Unauthorized;
        }
        catch (HttpRequestException e) { throw new InvalidOperationException($"No answer from {config.Address}: {e.Message}"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"No answer from {config.Address} in 20 seconds."); }
    }

    /// <summary>What the Test button says: "NVIDIA RTX 2000 Ada, 16 GB, 15.5 free".</summary>
    public static string HealthText(Health h) =>
        !h.Ok ? (h.Error is { Length: > 0 } e ? e : "The server answered, but it can't use its graphics card.")
        : h.Gpu is not { Length: > 0 } ? "The server answered, but it doesn't report a graphics card."
        : $"{h.Gpu}, {h.VramGb:0.#} GB, {h.VramFreeGb:0.#} free" + (h.Busy ? " (busy with a job now)" : "");

    // ---- the model --------------------------------------------------------------------------------

    /// <summary>
    /// POST /shape: the pictures, made into the model at <paramref name="outStl"/> with the cut-out picture beside it.
    /// Several pictures use the model that takes views (mv); one uses the mini model, finer for high. Not the full model:
    /// side by side (2026-12-22, a dragon and a fox, three tries each) the mini one kept closer to the picture every time.
    /// </summary>
    public static async Task<Generator3D.Made> ShapeAsync(Config config, string picture, string outStl, double heightMm, int seed, bool high,
                                                          string? back, string? left, string? right, CancellationToken ct = default)
    {
        if (config.Problem is { } problem) throw new InvalidOperationException(problem);
        var several = new[] { back, left, right }.Any(p => p is { Length: > 0 });
        var model = several ? "mv" : "mini";
        var images = new JsonObject { ["front"] = Picture(picture) };
        foreach (var (name, path) in new[] { ("back", back), ("left", left), ("right", right) })
            if (path is { Length: > 0 }) images[name] = Picture(path);
        var body = new JsonObject
        {
            ["images"] = images,
            ["model"] = model,
            ["height"] = heightMm,
            ["seed"] = seed,
            ["steps"] = 30,
            ["octree"] = high ? 380 : 256,
            ["flat_base"] = 0.02,
            ["max_faces"] = 400000,
        };

        using var http = new HttpClient { Timeout = ShapeTimeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        using var request = new HttpRequestMessage(HttpMethod.Post, config.Address + "/shape")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.Token);
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, ct); }
        catch (HttpRequestException e) { throw new InvalidOperationException($"The server didn't answer at {config.Address} ({e.Message})"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"The server took more than {ShapeTimeout.TotalMinutes:0} minutes, so it was stopped.");
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonObject? answer = null;
            try { answer = JsonNode.Parse(text) as JsonObject; } catch { /* not the generator's answer */ }
            var error = answer?["error"]?.ToString();
            if (!response.IsSuccessStatusCode || answer?["ok"]?.GetValue<bool>() != true)
            {
                if ((int)response.StatusCode == 401)
                    throw new InvalidOperationException("The server didn't accept the token. Put the right token in ⚙ Settings → Claude → 3D generator.");
                var said = error is { Length: > 0 } ? error : $"the answer was HTTP {(int)response.StatusCode}";
                throw new InvalidOperationException((int)response.StatusCode == 503
                    ? "The server can't take the job now: " + said
                    : "The server refused the model: " + said);
            }
            var stl = answer["stl"]?.ToString() ?? "";
            if (stl.Length == 0) throw new InvalidOperationException("The server's answer had no model in it.");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outStl))!);
            await File.WriteAllBytesAsync(outStl, Convert.FromBase64String(stl), ct);
            var cutout = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outStl))!,
                                      Path.GetFileNameWithoutExtension(outStl) + "-cutout.png");
            if (answer["cutout"]?.ToString() is { Length: > 0 } c)
                await File.WriteAllBytesAsync(cutout, Convert.FromBase64String(c), ct);
            var by = model == "mv" ? "the server (several views)" : $"the server ({model} model)";
            return new Generator3D.Made(outStl, File.Exists(cutout) ? cutout : "",
                answer["triangles"]?.GetValue<int>() ?? 0, answer["watertight"]?.GetValue<bool>() == true,
                answer["seconds"]?.GetValue<double>() ?? 0, by);
        }
    }

    /// <summary>
    /// The server, or this PC when it's set up and the server can't do it. The answer says which one made the model,
    /// and the note says once that the server didn't do it.
    /// </summary>
    public static async Task<Generator3D.Made> MakeAsync(Config server, bool pcReady, Func<Task<Generator3D.Made>> onThisPc,
                                                         string picture, string outStl, double heightMm, int seed, bool high,
                                                         string? back, string? left, string? right, CancellationToken ct = default)
    {
        if (server.Problem is { } problem)
        {
            if (!pcReady) throw new InvalidOperationException(problem + " Or set up the generator on this PC.");
            Log.Warn("3D generator: the server is chosen but not ready, so this PC makes the model: " + problem);
            var here = await onThisPc();
            return here with { Note = "The server is chosen but couldn't be used, so this PC made it with its smaller model. " + problem };
        }
        try { return await ShapeAsync(server, picture, outStl, heightMm, seed, high, back, left, right, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            if (!pcReady) throw;
            Log.Warn("3D generator: the server couldn't do it, so this PC makes the model", e);
            var made = await onThisPc();
            return made with { Note = "The server couldn't do it, so this PC made it. " + e.Message };
        }
    }

    static string Picture(string path)
    {
        if (!File.Exists(path)) throw new InvalidOperationException($"There's no picture at {path}.");
        return Convert.ToBase64String(File.ReadAllBytes(path));
    }
}
