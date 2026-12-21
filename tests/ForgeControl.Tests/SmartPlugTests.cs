using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// Smart plug (a Shelly plug that follows the chamber light): local HTTP and HTTPS commands against pretend plugs on
/// 127.0.0.1 (never a real plug), the saved address with the printer settings, and the printer's view of the plug.
/// </summary>
public class SmartPlugTests
{
    /// <summary>A pretend Shelly plug over plain HTTP: answers Switch.GetStatus and Switch.Set, and records each request.</summary>
    sealed class MockShelly : IDisposable
    {
        readonly HttpListener _listener = new();
        readonly CancellationTokenSource _cts = new();
        readonly Task _loop;
        public int Port { get; }
        public bool Output { get; set; }
        public List<string> Requests { get; } = new();
        /// <summary>When set, every request is answered with a redirect to this base (e.g. the same plug's HTTPS address).</summary>
        public string RedirectTo { get; set; } = "";
        public string StatusBody { get; set; } = "";
        public int FailStatus { get; set; }

        public MockShelly()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { break; }
                Handle(ctx);
            }
        }

        void Handle(HttpListenerContext ctx)
        {
            var url = ctx.Request.Url!;
            lock (Requests) Requests.Add($"{ctx.Request.HttpMethod} {url.PathAndQuery}");
            if (FailStatus != 0) { Reply(ctx, FailStatus, "{\"error\":\"boom\"}"); return; }
            if (RedirectTo.Length > 0)
            {
                ctx.Response.StatusCode = 302;
                ctx.Response.RedirectLocation = RedirectTo.TrimEnd('/') + url.PathAndQuery;
                ctx.Response.Close();
                return;
            }
            if (url.AbsolutePath == "/rpc/Switch.GetStatus")
            {
                Reply(ctx, 200, StatusBody.Length > 0 ? StatusBody : $"{{\"id\":0,\"source\":\"init\",\"output\":{(Output ? "true" : "false")},\"apower\":1.5}}");
                return;
            }
            if (url.AbsolutePath == "/rpc/Switch.Set")
            {
                var on = url.Query.Contains("on=true", StringComparison.OrdinalIgnoreCase);
                var was = Output;
                Output = on;
                Reply(ctx, 200, $"{{\"was_on\":{(was ? "true" : "false")}}}");
                return;
            }
            Reply(ctx, 404, "{\"error\":\"not found\"}");
        }

        static void Reply(HttpListenerContext ctx, int status, string json)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes);
            ctx.Response.Close();
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
            try { _loop.Wait(1000); } catch { }
        }
    }

    /// <summary>A pretend Shelly plug over HTTPS with its own self-signed certificate, as a plug with security on has.</summary>
    sealed class MockShellyHttps : IDisposable
    {
        readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource _cts = new();
        readonly X509Certificate2 _cert;
        public int Port { get; }
        public bool Output { get; set; }
        public List<string> Requests { get; } = new();
        public int Refused { get; private set; }
        public Exception? LastError { get; private set; }

        public MockShellyHttps()
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            // Re-import as a PFX so Windows gives SslStream a key it can use for the handshake.
            _cert = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.Exportable);
            _tcp.Start();
            Port = ((IPEndPoint)_tcp.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoopAsync);
        }

        async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await _tcp.AcceptTcpClientAsync(_cts.Token); } catch { break; }
                _ = Task.Run(() => ServeAsync(c));
            }
        }

        async Task ServeAsync(TcpClient c)
        {
            using (c)
            {
                try
                {
                    await using var ssl = new SslStream(c.GetStream(), false);
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _cert,
                        ClientCertificateRequired = false,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    }, CancellationToken.None);
                    using var reader = new StreamReader(ssl, Encoding.ASCII, false, 1024, leaveOpen: true);
                    var line = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(line)) return;
                    while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                    var target = line.Split(' ') is [_, var t, ..] ? t : "/";
                    var path = target.Split('?')[0];
                    string json;
                    if (path == "/rpc/Switch.GetStatus")
                    {
                        lock (Requests) Requests.Add($"GET {target}");
                        json = $"{{\"id\":0,\"output\":{(Output ? "true" : "false")}}}";
                    }
                    else if (path == "/rpc/Switch.Set")
                    {
                        lock (Requests) Requests.Add($"GET {target}");
                        var on = target.Contains("on=true", StringComparison.OrdinalIgnoreCase);
                        var was = Output;
                        Output = on;
                        json = $"{{\"was_on\":{(was ? "true" : "false")}}}";
                    }
                    else
                    {
                        var notFound = Encoding.ASCII.GetBytes($"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await ssl.WriteAsync(notFound);
                        await ssl.FlushAsync();
                        return;
                    }
                    var body = Encoding.UTF8.GetBytes(json);
                    var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                    await ssl.WriteAsync(head);
                    await ssl.WriteAsync(body);
                    await ssl.FlushAsync();
                }
                catch (Exception e)
                {
                    LastError = e;
                    Refused++;   // e.g. a plain HTTP request sent to the HTTPS port, or a failed handshake
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _tcp.Stop(); } catch { }
            _cert.Dispose();
        }
    }

    static int UnusedPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public void The_address_forms_and_their_orders_are_read()
    {
        static string[] Bases(string? text)
        {
            var p = ShellyPlug.TryCreate(text, out var error);
            Assert.Null(error);
            return p!.Bases.Select(b => b.ToString()).ToArray();
        }

        Assert.Equal(new[] { "http://10.0.0.150/", "https://10.0.0.150/" }, Bases("10.0.0.150"));
        Assert.Equal(new[] { "http://shellyplug-a1b2.local/", "https://shellyplug-a1b2.local/" }, Bases(" shellyplug-a1b2.local "));
        Assert.Equal(new[] { "http://10.0.0.150:8080/", "https://10.0.0.150:8080/" }, Bases("10.0.0.150:8080"));
        Assert.Equal(new[] { "http://10.0.0.150/" }, Bases("http://10.0.0.150"));
        Assert.Equal(new[] { "https://10.0.0.150/" }, Bases("https://10.0.0.150"));
        Assert.Equal(new[] { "http://10.0.0.150:8081/" }, Bases("http://10.0.0.150:8081/"));
        Assert.Equal(new[] { "https://10.0.0.150:8443/" }, Bases("https://10.0.0.150:8443"));

        foreach (var bad in new[] { null, "", "   ", "not an address", "hello world", "ftp://10.0.0.150" })
        {
            Assert.Null(ShellyPlug.TryCreate(bad, out var error));
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
    }

    [Fact]
    public async Task The_plug_switches_and_reports_its_real_state_over_http()
    {
        using var mock = new MockShelly();
        var plug = ShellyPlug.TryCreate($"http://127.0.0.1:{mock.Port}", out var error)!;
        Assert.Null(error);
        Assert.False(await plug.GetStateAsync());
        await plug.SetAsync(true);
        Assert.True(mock.Output);
        Assert.True(await plug.GetStateAsync());
        await plug.SetAsync(false);
        Assert.False(mock.Output);
        Assert.False(await plug.GetStateAsync());
        lock (mock.Requests)
        {
            Assert.Equal(new[]
            {
                "GET /rpc/Switch.GetStatus?id=0",
                "GET /rpc/Switch.Set?id=0&on=true",
                "GET /rpc/Switch.GetStatus?id=0",
                "GET /rpc/Switch.Set?id=0&on=false",
                "GET /rpc/Switch.GetStatus?id=0",
            }, mock.Requests);
        }
    }

    [Fact]
    public async Task A_plain_address_falls_back_to_https_when_the_plug_refuses_http_and_an_https_address_works()
    {
        using var tls = new MockShellyHttps { Output = true };
        // No scheme: ForgeControl tries HTTP first; the plug only answers HTTPS, so it uses that.
        var auto = ShellyPlug.TryCreate($"127.0.0.1:{tls.Port}", out _)!;
        Assert.Equal(2, auto.Bases.Count);
        Assert.True(await auto.GetStateAsync());
        await auto.SetAsync(false);
        Assert.False(tls.Output);
        Assert.False(await auto.GetStateAsync());
        Assert.True(tls.Refused >= 1);   // the plain HTTP try reached the HTTPS-only plug and failed

        // An https:// address goes straight to HTTPS with the plug's own certificate accepted.
        var direct = ShellyPlug.TryCreate($"https://127.0.0.1:{tls.Port}", out _)!;
        Assert.Single(direct.Bases);
        Assert.False(await direct.GetStateAsync());
        await direct.SetAsync(true);
        Assert.True(tls.Output);
        Assert.True(await direct.GetStateAsync());
    }

    [Fact]
    public async Task A_redirect_from_http_to_https_is_followed()
    {
        using var tls = new MockShellyHttps { Output = true };
        using var http = new MockShelly { RedirectTo = $"https://127.0.0.1:{tls.Port}" };
        var plug = ShellyPlug.TryCreate($"http://127.0.0.1:{http.Port}", out _)!;
        Assert.True(await plug.GetStateAsync());
        await plug.SetAsync(false);
        Assert.False(tls.Output);
        lock (http.Requests) Assert.Contains("GET /rpc/Switch.GetStatus?id=0", http.Requests);
        lock (tls.Requests) Assert.Contains("GET /rpc/Switch.Set?id=0&on=false", tls.Requests);
    }

    [Fact]
    public async Task A_wrong_answer_or_a_dead_plug_gives_a_clear_error()
    {
        using (var mock = new MockShelly { StatusBody = "{\"foo\":1}" })
        {
            var plug = ShellyPlug.TryCreate($"http://127.0.0.1:{mock.Port}", out _)!;
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => plug.GetStateAsync());
            Assert.Contains("didn't say whether it is on", e.Message);
        }
        using (var mock = new MockShelly { FailStatus = 500 })
        {
            var plug = ShellyPlug.TryCreate($"http://127.0.0.1:{mock.Port}", out _)!;
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => plug.GetStateAsync());
            Assert.Contains("No answer from the plug", e.Message);
            Assert.Contains("500", e.Message);
        }
        {
            var plug = ShellyPlug.TryCreate($"http://127.0.0.1:{UnusedPort()}", out _)!;
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => plug.GetStateAsync());
            Assert.Contains("No answer from the plug", e.Message);
        }
    }

    [Fact]
    public void The_plug_address_is_kept_with_the_printer_settings_and_reaches_clients()
    {
        var s = new AppSettings { Printers = { new PrinterConfig { Name = "Forge One", Host = "10.0.0.51", PlugHost = "10.0.0.150" } } };
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
        Assert.Equal("10.0.0.150", back.Printers[0].PlugHost);
        // A printer without a plug still reads as before.
        var plain = JsonSerializer.Deserialize<PrinterConfig>("{\"Name\":\"P\",\"Host\":\"h\"}")!;
        Assert.Null(plain.PlugHost);

        var hub = new List<HubPrinter> { new("Forge One", "10.0.0.51", 7125, 80, false, "u1", "10.0.0.150") };
        Assert.Equal("10.0.0.150", HubClient.ToConfigs(hub)[0].PlugHost);
        // The server's plug reaches a client; a plug set only on this PC is kept when the server has none.
        var theirs = new List<HubPrinter>
        {
            new("Forge One", "10.0.0.51", 7125, 80, false, "u1", "10.0.0.150"),
            new("Forge Two", "10.0.0.52", 7125, 80),
        };
        var mine = new List<PrinterConfig>
        {
            new() { Name = "Forge One", Host = "10.0.0.51", PlugHost = "10.0.0.199" },
            new() { Name = "Forge Two", Host = "10.0.0.52", PlugHost = "10.0.0.160" },
        };
        var mirrored = HubClient.Mirror(theirs, mine);
        Assert.Equal("10.0.0.150", mirrored[0].PlugHost);
        Assert.Equal("10.0.0.160", mirrored[1].PlugHost);
        Assert.False(HubClient.SamePrinters(mirrored, mine));
        var same = new List<PrinterConfig>
        {
            new() { Name = "Forge One", Host = "10.0.0.51", PlugHost = "10.0.0.150" },
            new() { Name = "Forge Two", Host = "10.0.0.52", PlugHost = "10.0.0.160" },
        };
        Assert.True(HubClient.SamePrinters(mirrored, same));
        var changed = new List<PrinterConfig>
        {
            new() { Name = "Forge One", Host = "10.0.0.51", PlugHost = "10.0.0.151" },
            new() { Name = "Forge Two", Host = "10.0.0.52", PlugHost = "10.0.0.160" },
        };
        Assert.False(HubClient.SamePrinters(mirrored, changed));
    }

    [Fact]
    public async Task The_printer_reads_the_plugs_real_state_and_saves_its_address()
    {
        using var mock = new MockShelly();
        var vm = new PrinterViewModel(new PrinterConfig { Name = "Test U1", Host = "127.0.0.1", PlugHost = $"http://127.0.0.1:{mock.Port}" });
        try
        {
            Assert.True(vm.HasPlug);
            Assert.Null(vm.PlugOn);
            await vm.RefreshPlugAsync();
            Assert.False(vm.PlugOn);
            Assert.Equal("Plug is off", vm.PlugStateText);

            // Someone switches the plug: the printer's view shows the plug's real state, not a guess.
            mock.Output = true;
            await vm.RefreshPlugAsync();
            Assert.True(vm.PlugOn);
            Assert.Equal("Plug is on", vm.PlugStateText);
            Assert.Contains("plug on", vm.LightTip);

            // Switching the plug changes the mock and the shown state.
            await vm.SetPlugAsync(false);
            Assert.False(mock.Output);
            Assert.False(vm.PlugOn);
            await vm.RefreshPlugAsync();
            Assert.False(mock.Output);
            Assert.False(vm.PlugOn);

            // A bad address is refused and the saved one stays; clearing removes the plug.
            Assert.NotNull(vm.SetPlugAddress("not an address"));
            Assert.True(vm.HasPlug);
            Assert.Null(vm.SetPlugAddress(null));
            Assert.False(vm.HasPlug);
            Assert.Null(vm.Config.PlugHost);
            Assert.Equal("No plug set", vm.PlugStateText);
        }
        finally { await vm.DisposeAsync(); }
    }

    [Fact]
    public async Task A_plug_that_stops_answering_shows_the_reason_and_keeps_trying()
    {
        var port = UnusedPort();
        var vm = new PrinterViewModel(new PrinterConfig { Name = "Test U1", Host = "127.0.0.1", PlugHost = $"http://127.0.0.1:{port}" });
        try
        {
            await vm.RefreshPlugAsync();
            Assert.Null(vm.PlugOn);
            Assert.Contains("No answer from the plug", vm.PlugNote);
            Assert.Equal("No answer yet", vm.PlugStateText);
        }
        finally { await vm.DisposeAsync(); }
    }

    [Fact]
    public void Help_gives_the_smart_plug_setup_steps()
    {
        var section = Assert.Single(HelpText.Sections.Where(s => s.Title.Contains("Smart plug", StringComparison.OrdinalIgnoreCase)));
        var text = string.Join("\n", section.Items);
        Assert.Contains("Shelly", text);
        Assert.Contains("Gen2", text);
        Assert.Contains("2.4 GHz", text);
        Assert.Contains("10.0.0.150", text);
        Assert.Contains("HTTPS", text);
        Assert.Contains("Smart plug", text);
        // The printers tab and printer window also mention it.
        Assert.Contains("smart plug", string.Join("\n", HelpText.Sections.First(s => s.Title == "Printers tab").Items), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Smart plug", string.Join("\n", HelpText.Sections.First(s => s.Title == "Printer window (Details on a card)").Items));
    }
}
