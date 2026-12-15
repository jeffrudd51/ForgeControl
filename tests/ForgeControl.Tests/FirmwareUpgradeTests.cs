using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ForgeControl.Services;
using Xunit;

/// <summary>
/// The firmware install call against a pretend printer on 127.0.0.1. Never a real printer: a real call installs
/// firmware.
/// </summary>
public class FirmwareUpgradeTests
{
    sealed class Printer : IDisposable
    {
        public HttpListener Listener { get; } = new();
        public int Port { get; }
        public string Method = "", Path = "", ContentType = "", Body = "";

        public Printer()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            Listener.Start();
        }

        public async Task<HttpListenerContext> Accept()
        {
            var ctx = await Listener.GetContextAsync();
            Method = ctx.Request.HttpMethod;
            Path = ctx.Request.Url?.AbsolutePath ?? "";
            ContentType = ctx.Request.ContentType ?? "";
            using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
            Body = await reader.ReadToEndAsync();
            return ctx;
        }

        public void Dispose()
        {
            try { Listener.Stop(); } catch { }
            try { Listener.Close(); } catch { }
        }
    }

    static async Task Send(HttpListenerContext ctx, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        await ctx.Response.OutputStream.WriteAsync(bytes);
        await ctx.Response.OutputStream.FlushAsync();
    }

    [Fact]
    public async Task Lines_with_pauses_and_SUCCESS_install_and_the_url_is_posted()
    {
        using var printer = new Printer();
        var server = Task.Run(async () =>
        {
            var ctx = await printer.Accept();
            ctx.Response.StatusCode = 200;
            ctx.Response.SendChunked = true;
            ctx.Response.ContentType = "text/plain";
            await Send(ctx, "Downloading...");
            await Task.Delay(200);
            await Send(ctx, "Verifying...");
            await Task.Delay(200);
            await Send(ctx, "SUCCESS: Upgrade complete, rebooting");
            ctx.Response.Close();
        });

        var api = new FirmwareConfigApi("127.0.0.1", printer.Port);
        var callback = new List<string>();
        var (outcome, lines) = await api.UpgradeAsync(" https://example.com/fw.bin ", callback.Add, TimeSpan.FromSeconds(5));
        await server;

        Assert.Equal(FirmwareConfigApi.Outcome.Installed, outcome);
        Assert.Equal(new[] { "Downloading...", "Verifying...", "SUCCESS: Upgrade complete, rebooting" }, lines);
        Assert.Equal(lines, callback);   // once per line, in order
        Assert.Equal("POST", printer.Method);
        Assert.Equal("/firmware-config/api/upgrade/url", printer.Path);
        Assert.Equal("{\"url\":\"https://example.com/fw.bin\"}", printer.Body);
        Assert.Equal("application/json", printer.ContentType);
    }

    [Fact]
    public async Task An_ERROR_line_fails()
    {
        using var printer = new Printer();
        var server = Task.Run(async () =>
        {
            var ctx = await printer.Accept();
            ctx.Response.StatusCode = 200;
            ctx.Response.SendChunked = true;
            await Send(ctx, "Downloading...");
            await Task.Delay(100);
            await Send(ctx, "ERROR: bad checksum");
            ctx.Response.Close();
        });

        var api = new FirmwareConfigApi("127.0.0.1", printer.Port);
        var (outcome, lines) = await api.UpgradeAsync("https://example.com/fw.bin", null, TimeSpan.FromSeconds(5));
        await server;

        Assert.Equal(FirmwareConfigApi.Outcome.Failed, outcome);
        Assert.Equal(new[] { "Downloading...", "ERROR: bad checksum" }, lines);
    }

    [Fact]
    public async Task An_HTTP_401_answer_fails_and_says_401()
    {
        using var printer = new Printer();
        var server = Task.Run(async () =>
        {
            var ctx = await printer.Accept();
            ctx.Response.StatusCode = 401;
            ctx.Response.ContentLength64 = 0;
            ctx.Response.Close();
        });

        var api = new FirmwareConfigApi("127.0.0.1", printer.Port);
        var (outcome, lines) = await api.UpgradeAsync("https://example.com/fw.bin", null, TimeSpan.FromSeconds(5));
        await server;

        Assert.Equal(FirmwareConfigApi.Outcome.Failed, outcome);
        var line = Assert.Single(lines);
        Assert.Contains("401", line);
        Assert.Contains("HTTP 401", line);
    }

    [Fact]
    public async Task Two_lines_then_a_dropped_connection_is_unknown()
    {
        using var printer = new Printer();
        var server = Task.Run(async () =>
        {
            var ctx = await printer.Accept();
            ctx.Response.StatusCode = 200;
            ctx.Response.SendChunked = true;
            await Send(ctx, "Downloading...");
            await Task.Delay(100);
            await Send(ctx, "Verifying...");
            await Task.Delay(50);
            ctx.Response.Abort();   // the printer restarts mid-answer
        });

        var api = new FirmwareConfigApi("127.0.0.1", printer.Port);
        var (outcome, lines) = await api.UpgradeAsync("https://example.com/fw.bin", null, TimeSpan.FromSeconds(5));
        await server;

        Assert.Equal(FirmwareConfigApi.Outcome.Unknown, outcome);
        Assert.Equal(2, lines.Take(2).Count());
        Assert.Equal("Downloading...", lines[0]);
        Assert.Equal("Verifying...", lines[1]);
        Assert.Single(lines, l => l.StartsWith("(the printer stopped answering"));
        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public async Task SUCCESS_then_a_dropped_connection_is_still_installed()
    {
        using var printer = new Printer();
        var server = Task.Run(async () =>
        {
            var ctx = await printer.Accept();
            ctx.Response.StatusCode = 200;
            ctx.Response.SendChunked = true;
            await Send(ctx, "SUCCESS: Upgrade complete, rebooting");
            await Task.Delay(50);
            ctx.Response.Abort();
        });

        var api = new FirmwareConfigApi("127.0.0.1", printer.Port);
        var (outcome, lines) = await api.UpgradeAsync("https://example.com/fw.bin", null, TimeSpan.FromSeconds(5));
        await server;

        Assert.Equal(FirmwareConfigApi.Outcome.Installed, outcome);
        Assert.Contains("SUCCESS: Upgrade complete, rebooting", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("(the printer stopped answering"));
    }

    [Fact]
    public async Task A_quiet_printer_ends_the_call_at_the_stall_time()
    {
        using var printer = new Printer();
        using var stop = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            var ctx = await printer.Accept();
            ctx.Response.StatusCode = 200;
            ctx.Response.SendChunked = true;
            await Send(ctx, "Downloading...");
            try { await Task.Delay(TimeSpan.FromSeconds(30), stop.Token); } catch (OperationCanceledException) { }
            try { ctx.Response.Abort(); } catch { }
        });

        var api = new FirmwareConfigApi("127.0.0.1", printer.Port);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (outcome, lines) = await api.UpgradeAsync("https://example.com/fw.bin", null, TimeSpan.FromSeconds(1));
        sw.Stop();
        stop.Cancel();
        await server;

        Assert.Equal(FirmwareConfigApi.Outcome.Unknown, outcome);
        Assert.Equal("Downloading...", lines[0]);
        Assert.Single(lines, l => l.StartsWith("(the printer stopped answering"));
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.8, 6);
    }
}
