using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ForgeControl.Services;

/// <summary>
/// The MCP server ("forgecontrol") that gives the Claude panel <see cref="ClaudeTools"/>: on this PC only
/// (127.0.0.1, a port picked at start), with a secret token made fresh every time ForgeControl starts.
/// Speaks just what Claude Code needs over HTTP: initialize, tools/list, tools/call, ping.
/// </summary>
public static class ClaudeMcpServer
{
    static WebApplication? _app;
    static readonly object Gate = new();

    public static string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    public static string? Url { get; private set; }

    /// <summary>Starts it once; later calls return the address. Null if it couldn't start (the panel then works without it).</summary>
    public static string? EnsureStarted()
    {
        lock (Gate)
        {
            if (Url != null) return Url;
            try
            {
                var builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
                var app = builder.Build();
                app.MapPost("/mcp", (RequestDelegate)Handle);
                app.MapGet("/mcp", (RequestDelegate)(ctx => { ctx.Response.StatusCode = 405; return Task.CompletedTask; }));   // no event stream
                Task.Run(() => app.StartAsync()).GetAwaiter().GetResult();
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                Url = address.TrimEnd('/') + "/mcp";
                _app = app;
                Log.Info($"Claude tools ready at {Url}");
            }
            catch (Exception e)
            {
                Log.Warn("Claude tools couldn't start; the Claude panel works without them", e);
                Url = null;
            }
            return Url;
        }
    }

    /// <summary>One POST: written straight to the response (a JSON reply, or 202 for notifications, 401 without the token).</summary>
    static async Task Handle(HttpContext ctx)
    {
        async Task Send(JsonNode reply)
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(reply.ToJsonString());
        }
        if (ctx.Request.Headers.Authorization.ToString() != $"Bearer {Token}") { ctx.Response.StatusCode = 401; return; }
        JsonNode? body;
        try { body = await JsonNode.ParseAsync(ctx.Request.Body); }
        catch { await Send(Error(null, -32700, "Parse error")); return; }
        if (body is JsonArray batch)
        {
            var replies = new JsonArray();
            foreach (var m in batch.OfType<JsonObject>())
                if (await Reply(m) is { } r) replies.Add(r);
            if (replies.Count == 0) ctx.Response.StatusCode = 202; else await Send(replies);
            return;
        }
        if (body is not JsonObject msg) { await Send(Error(null, -32600, "Invalid request")); return; }
        var reply = await Reply(msg);
        if (reply == null) ctx.Response.StatusCode = 202; else await Send(reply);
    }

    /// <summary>The answer to one JSON-RPC message, or null for a notification.</summary>
    public static async Task<JsonObject?> Reply(JsonObject msg)
    {
        var id = msg["id"]?.DeepClone();
        var method = msg["method"]?.ToString() ?? "";
        if (id == null) return null;   // notifications (initialized, cancelled…): nothing to answer
        switch (method)
        {
            case "initialize":
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = msg["params"]?["protocolVersion"]?.ToString() ?? "2025-03-26",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "forgecontrol", ["version"] = Installer.Version },
                    ["instructions"] = "ForgeControl's own printer actions. Use them only for what the person asked for in the chat.",
                });
            case "ping":
                return Result(id, new JsonObject());
            case "tools/list":
                return Result(id, new JsonObject { ["tools"] = ClaudeTools.List() });
            case "tools/call":
            {
                var name = msg["params"]?["name"]?.ToString() ?? "";
                var args = msg["params"]?["arguments"] as JsonObject ?? new JsonObject();
                var (text, error) = await ClaudeTools.CallAsync(name, args);
                var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
                // The tools made for looking hand the picture itself over, so Claude always sees it.
                if (!error && ClaudeTools.ShowsPicture(name) && Views.ClaudePanel.PreviewIn(text) is { } picture)
                    try { content.Add(Photos.Block(picture, mcp: true)); }
                    catch (Exception e) { Log.Warn($"Claude tool {name}: its picture couldn't be handed over", e); }
                return Result(id, new JsonObject
                {
                    ["content"] = content,
                    ["isError"] = error,
                });
            }
            default:
                return Error(id, -32601, $"Method not found: {method}");
        }
    }

    static JsonObject Result(JsonNode? id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
}
