using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Send to MultiACE: the gcode goes to its preflight inbox the way its slicer plugin sends it. A pretend printer, never a real one.</summary>
public class MultiAceInboxTests
{
    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    [Fact]
    public async Task A_plate_goes_to_the_inbox_as_a_file_field_with_its_name()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var gcode = Path.Combine(Path.GetTempPath(), "fc-inbox-" + Guid.NewGuid().ToString("N")[..8] + ".gcode");
        File.WriteAllText(gcode, "; HEADER_BLOCK_START\nG28\n");
        try
        {
            string? body = null, origin = null, path = null, type = null;
            var serve = Task.Run(async () =>
            {
                var ctx = await listener.GetContextAsync();
                (path, origin, type) = (ctx.Request.Url!.AbsolutePath, ctx.Request.Headers["Origin"], ctx.Request.ContentType);
                using (var r = new StreamReader(ctx.Request.InputStream)) body = await r.ReadToEndAsync();
                var answer = Encoding.UTF8.GetBytes("{\"ok\":true,\"name\":\"Benchy plate 1.gcode\",\"size\":24}");
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(answer);
                ctx.Response.Close();
            });
            var seen = 0.0;
            await new MultiAceApi("127.0.0.1", port).InboxSendAsync(gcode, "Benchy plate 1.gcode", new SyncProgress(v => seen = v));
            await serve;
            Assert.Equal("/multiace/api/preflight/inbox", path);
            Assert.Equal($"http://127.0.0.1:{port}", origin);
            Assert.StartsWith("multipart/form-data", type);
            Assert.Contains("name=file", body);
            Assert.Contains("filename=\"Benchy plate 1.gcode\"", body);
            Assert.Contains("; HEADER_BLOCK_START\nG28\n", body);
            Assert.Equal(1.0, seen);
        }
        finally { listener.Stop(); File.Delete(gcode); }
    }

    [Fact]
    public async Task MultiACEs_refusal_is_passed_on_in_its_own_words()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var gcode = Path.Combine(Path.GetTempPath(), "fc-inbox-" + Guid.NewGuid().ToString("N")[..8] + ".gcode");
        File.WriteAllText(gcode, "; multiACE processed: yes\n");
        try
        {
            var serve = Task.Run(async () =>
            {
                var ctx = await listener.GetContextAsync();
                using (var r = new StreamReader(ctx.Request.InputStream)) await r.ReadToEndAsync();
                ctx.Response.StatusCode = 409;
                var answer = Encoding.UTF8.GetBytes("{\"detail\":\"this file is already multiACE-processed\"}");
                await ctx.Response.OutputStream.WriteAsync(answer);
                ctx.Response.Close();
            });
            var e = await Assert.ThrowsAsync<MoonrakerException>(() => new MultiAceApi("127.0.0.1", port).InboxSendAsync(gcode, "x.gcode"));
            await serve;
            Assert.Equal("this file is already multiACE-processed", e.Message);
        }
        finally { listener.Stop(); File.Delete(gcode); }
    }

    sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
