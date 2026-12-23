using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// The generator server: a fake HTTP server on a free port checks the token and the JSON it's sent, and answers a small
/// STL. Also the fallback to this PC, a busy server's message, and the token never reaching settings.json in plain text.
/// </summary>
public class GeneratorServerTests
{
    [Fact]
    public async Task The_server_makes_the_model_from_several_pictures()
    {
        using var server = new FakeServer("tok-123");
        var dir = Temp();
        try
        {
            var front = Picture(dir, "front.png");
            var back = Picture(dir, "back.png");
            var left = Picture(dir, "left.png");
            var right = Picture(dir, "right.png");

            var made = await GeneratorServer.ShapeAsync(new GeneratorServer.Config(server.Address, "tok-123"),
                front, Path.Combine(dir, "fox.stl"), 60, 7, true, back, left, right);

            Assert.Equal("Bearer tok-123", server.GotAuthorization);
            Assert.Equal("mv", server.Body!["model"]!.ToString());
            var images = server.Body["images"]!.AsObject();
            Assert.Equal(new[] { "back", "front", "left", "right" }, images.Select(i => i.Key).OrderBy(k => k));
            Assert.Equal(Convert.ToBase64String(File.ReadAllBytes(front)), images["front"]!.ToString());
            Assert.Equal(60, server.Body["height"]!.GetValue<double>());
            Assert.Equal("the server (several views)", made.By);
            Assert.True(File.Exists(made.Stl));
            Assert.Equal(TinyStl().Length, new FileInfo(made.Stl).Length);
            Assert.True(File.Exists(made.Cutout));
            Assert.Equal(1, made.Triangles);
            Assert.True(made.Watertight);

            // The front picture alone uses the mini model, finer for high.
            await GeneratorServer.ShapeAsync(new GeneratorServer.Config(server.Address, "tok-123"),
                front, Path.Combine(dir, "one.stl"), 60, 7, false, null, null, null);
            Assert.Equal("mini", server.Body!["model"]!.ToString());
            await GeneratorServer.ShapeAsync(new GeneratorServer.Config(server.Address, "tok-123"),
                front, Path.Combine(dir, "two.stl"), 60, 7, true, null, null, null);
            Assert.Equal("mini", server.Body!["model"]!.ToString());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task A_wrong_token_is_refused_with_a_clear_message()
    {
        using var server = new FakeServer("the real token");
        var dir = Temp();
        try
        {
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => GeneratorServer.ShapeAsync(
                new GeneratorServer.Config(server.Address, "the wrong token"), Picture(dir, "front.png"),
                Path.Combine(dir, "fox.stl"), 60, 7, true, null, null, null));
            Assert.Contains("didn't accept the token", e.Message);
            Assert.DoesNotContain("the wrong token", e.Message);
            Assert.False(File.Exists(Path.Combine(dir, "fox.stl")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task It_makes_the_model_on_this_PC_when_the_server_is_down()
    {
        var dir = Temp();
        try
        {
            // A port with nothing listening on it: the connection is refused at once.
            var port = FreePort();
            var made = await GeneratorServer.MakeAsync(
                new GeneratorServer.Config($"http://127.0.0.1:{port}", "tok"), pcReady: true,
                () => Task.FromResult(new Generator3D.Made("here.stl", "here-cutout.png", 12, true, 1, "this PC (mini model)")),
                Picture(dir, "front.png"), Path.Combine(dir, "fox.stl"), 60, 7, true, null, null, null);

            Assert.Equal("here.stl", made.Stl);
            Assert.Equal("this PC (mini model)", made.By);
            Assert.Contains("so this PC made it", made.Note);
            Assert.Contains("didn't answer", made.Note);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task A_server_without_its_token_is_said_not_passed_over()
    {
        var made = await GeneratorServer.MakeAsync(new GeneratorServer.Config("http://127.0.0.1:8090", ""), pcReady: true,
            () => Task.FromResult(new Generator3D.Made("here.stl", "", 12, true, 1)), "front.png", "fox.stl", 60, 7, true, null, null, null);
        Assert.Equal("here.stl", made.Stl);
        Assert.Contains("token isn't saved", made.Note);
    }

    [Fact]
    public async Task The_test_tells_a_right_token_from_a_wrong_one()
    {
        using var server = new FakeServer("tok");
        Assert.True(await GeneratorServer.TokenAcceptedAsync(new GeneratorServer.Config(server.Address, "tok")));
        Assert.False(await GeneratorServer.TokenAcceptedAsync(new GeneratorServer.Config(server.Address, "other")));
        Assert.False(await GeneratorServer.TokenAcceptedAsync(new GeneratorServer.Config(server.Address, "")));
    }

    [Fact]
    public async Task The_servers_busy_message_is_passed_on_when_this_PC_can_not_make_it()
    {
        using var server = new FakeServer("tok", status: 503, error: "the graphics card is busy with another job");
        var dir = Temp();
        try
        {
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => GeneratorServer.MakeAsync(
                new GeneratorServer.Config(server.Address, "tok"), pcReady: false,
                () => throw new InvalidOperationException("this PC should not be asked"),
                Picture(dir, "front.png"), Path.Combine(dir, "fox.stl"), 60, 7, true, null, null, null));
            Assert.Contains("graphics card is busy with another job", e.Message);
            Assert.Contains("can't take the job now", e.Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task The_health_answer_names_the_card()
    {
        using var server = new FakeServer("tok");
        var health = await GeneratorServer.HealthAsync(server.Address);
        Assert.True(health.Ok);
        Assert.Equal("NVIDIA RTX 2000 Ada, 16 GB, 15.5 free", GeneratorServer.HealthText(health));
    }

    [Fact]
    public void The_token_is_kept_encrypted_in_settings_json()
    {
        var was = Environment.GetEnvironmentVariable("FORGECONTROL_PROFILE");
        Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", "gen-server-" + Guid.NewGuid().ToString("N"));
        var folder = AppSettings.Folder;
        try
        {
            const string token = "secret-token-123";
            var s = new AppSettings { GeneratorOn = GeneratorServer.OnServer, GeneratorServer = "http://127.0.0.1:8090" };
            GeneratorServer.SaveToken(s, token);
            Assert.NotEqual(token, s.GeneratorToken);
            s.Save();

            var text = File.ReadAllText(AppSettings.FilePath);
            Assert.DoesNotContain(token, text);
            Assert.DoesNotContain(token, text.Replace("\\/", "/").Replace("\\u0022", "\""));

            var loaded = AppSettings.Load();
            Assert.Equal(GeneratorServer.OnServer, loaded.GeneratorOn);
            Assert.Equal("http://127.0.0.1:8090", loaded.GeneratorServer);
            Assert.True(GeneratorServer.HasToken(loaded));
            Assert.Equal(token, GeneratorServer.Token(loaded));

            // A cleared token is empty, not an encrypted blank.
            GeneratorServer.SaveToken(loaded, "");
            Assert.Null(loaded.GeneratorToken);
            Assert.False(GeneratorServer.HasToken(loaded));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_PROFILE", was);
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { /* the test's own folder */ }
        }
    }

    // ---- helpers ---------------------------------------------------------------------------------

    static string Temp()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gen-server-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static string Picture(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        return path;
    }

    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>One triangle, 84 + 50 bytes: a model file the client can write and read back.</summary>
    static byte[] TinyStl()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(new byte[80]);
        w.Write(1u);
        w.Write(0f); w.Write(0f); w.Write(1f);
        w.Write(0f); w.Write(0f); w.Write(0f);
        w.Write(10f); w.Write(0f); w.Write(0f);
        w.Write(0f); w.Write(10f); w.Write(0f);
        w.Write((ushort)0);
        return stream.ToArray();
    }

    /// <summary>The forge-generator's two answers: /health with no token, /shape with one.</summary>
    sealed class FakeServer : IDisposable
    {
        readonly HttpListener _listener = new();
        readonly Task _loop;
        readonly string _token;

        public FakeServer(string token, int status = 200, string? error = null)
        {
            _token = token;
            Status = status;
            Error = error;
            Port = FreePort();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        public int Port { get; }
        public string Address => $"http://127.0.0.1:{Port}";
        public int Status { get; }
        public string? Error { get; }
        public string? GotAuthorization { get; private set; }
        public JsonObject? Body { get; private set; }

        async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception) { return; }
                try { Answer(context); }
                catch (Exception) { /* the test sees the client's failure */ }
            }
        }

        void Answer(HttpListenerContext context)
        {
            var path = context.Request.Url!.AbsolutePath.TrimEnd('/');
            if (path == "/health")
            {
                Write(context, 200, new JsonObject
                {
                    ["ok"] = true, ["gpu"] = "NVIDIA RTX 2000 Ada", ["vram_gb"] = 16, ["vram_free_gb"] = 15.5,
                    ["models"] = new JsonArray("mini", "full", "mv"), ["busy"] = false, ["loaded"] = "full",
                });
                return;
            }
            GotAuthorization = context.Request.Headers["Authorization"];
            string sent;
            using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) sent = reader.ReadToEnd();
            if (sent.Length == 0)   // as the real one: the token first, then "no body"
            {
                Write(context, GotAuthorization == "Bearer " + _token ? 413 : 401, new JsonObject { ["ok"] = false, ["error"] = "no" });
                return;
            }
            Body = JsonNode.Parse(sent) as JsonObject;
            if (Status != 200)
            {
                Write(context, Status, new JsonObject { ["ok"] = false, ["error"] = Error });
                return;
            }
            if (GotAuthorization != "Bearer " + _token)
            {
                Write(context, 401, new JsonObject { ["ok"] = false, ["error"] = "wrong or missing token" });
                return;
            }
            Write(context, 200, new JsonObject
            {
                ["ok"] = true, ["model"] = Body?["model"]?.ToString() ?? "full",
                ["stl"] = Convert.ToBase64String(TinyStl()), ["cutout"] = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47]),
                ["triangles"] = 1, ["watertight"] = true, ["seconds"] = 2.5,
                ["size_mm"] = new JsonArray(1, 1, 1),
            });
        }

        static void Write(HttpListenerContext context, int status, JsonObject body)
        {
            var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes);
            context.Response.Close();
        }

        public void Dispose()
        {
            try { _listener.Stop(); _listener.Close(); } catch { }
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }
    }
}
