using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// One Claude Code conversation, driven through its stream-json mode: messages go in on stdin, everything
/// Claude does comes back as JSON lines on stdout, and permission questions come to us to answer.
/// Events are raised on the UI thread.
/// </summary>
public sealed class ClaudeSession : IDisposable
{
    readonly SynchronizationContext _ui;
    Process? _proc;
    int _nextRequest;

    public string? SessionId { get; private set; }
    public bool Running => _proc is { HasExited: false };
    public bool Busy { get; private set; }

    /// <summary>Live text of the reply being written (partial).</summary>
    public event Action<string>? TextDelta;
    /// <summary>A finished block of Claude's reply text.</summary>
    public event Action<string>? Text;
    /// <summary>Claude is using a tool: (id, tool name, input).</summary>
    public event Action<string, string, JsonObject>? ToolUse;
    /// <summary>A tool finished: (id, output text, was it an error).</summary>
    public event Action<string, string, bool>? ToolResult;
    /// <summary>Claude asks permission: (request id, tool name, input, suggested "always allow" rules or null). Answer with <see cref="Answer"/>.</summary>
    public event Action<string, string, JsonObject, JsonArray?>? PermissionAsked;
    /// <summary>The turn is over (Claude is waiting for you): (error text or null).</summary>
    public event Action<string?>? TurnEnded;
    public event Action<bool>? BusyChanged;
    /// <summary>The process stopped (crash, not signed in, …): (reason).</summary>
    public event Action<string>? Exited;

    public ClaudeSession() => _ui = SynchronizationContext.Current ?? new SynchronizationContext();

    /// <summary>Where the claude CLI is: on PATH, or the native installer's place.</summary>
    public static string? FindClaude()
    {
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        if (File.Exists(local)) return local;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (var name in new[] { "claude.exe", "claude.cmd" })
            {
                try
                {
                    var p = Path.Combine(dir.Trim(), name);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
        }
        return null;
    }

    /// <summary>How the session was started (model, effort, permission mode): a change means starting it again.</summary>
    public string Options { get; private set; } = "";

    /// <summary>Starts Claude Code. <paramref name="model"/> and <paramref name="effort"/> may be null (its defaults);
    /// <paramref name="auto"/> uses its auto permission mode; <paramref name="settingsFile"/> adds rules (--settings).</summary>
    public void Start(string workDir, string systemPrompt, string? mcpConfigFile, IEnumerable<string> extraDirs, string? resumeId,
                      string? model = null, string? effort = null, bool auto = false, string? settingsFile = null, bool trusted = false)
    {
        Options = $"{model}|{effort}|{auto}|{trusted}";
        var exe = FindClaude() ?? throw new FileNotFoundException(
            "Claude Code isn't installed on this PC. Install it from claude.com/claude-code, sign in once in a terminal (run \"claude\"), then try again.");

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
                                  "--include-partial-messages", "--permission-prompts", "host", "--permission-prompt-tool", "stdio" })
            psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--append-system-prompt");
        psi.ArgumentList.Add(systemPrompt);
        if (mcpConfigFile != null) { psi.ArgumentList.Add("--mcp-config"); psi.ArgumentList.Add(mcpConfigFile); }
        if (!string.IsNullOrEmpty(model)) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model); }
        if (!string.IsNullOrEmpty(effort)) { psi.ArgumentList.Add("--effort"); psi.ArgumentList.Add(effort); }
        // Trusted for this session (the person's switch in the panel): nothing asks. Otherwise auto, or asking for everything.
        if (trusted) { psi.ArgumentList.Add("--permission-mode"); psi.ArgumentList.Add("bypassPermissions"); }
        else if (auto) { psi.ArgumentList.Add("--permission-mode"); psi.ArgumentList.Add("auto"); }
        if (settingsFile != null) { psi.ArgumentList.Add("--settings"); psi.ArgumentList.Add(settingsFile); }
        foreach (var d in extraDirs.Where(Directory.Exists)) { psi.ArgumentList.Add("--add-dir"); psi.ArgumentList.Add(d); }
        if (resumeId != null) { psi.ArgumentList.Add("--resume"); psi.ArgumentList.Add(resumeId); }

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stderr = new StringBuilder();
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data); };
        proc.Exited += (_, _) => Post(() =>
        {
            SetBusy(false);
            string err;
            lock (stderr) err = stderr.ToString().Trim();
            Exited?.Invoke(err.Length > 0 ? err : $"Claude stopped (exit code {SafeExit(proc)}).");
        });
        proc.Start();
        proc.BeginErrorReadLine();
        _proc = proc;
        _ = Task.Run(() => ReadLoop(proc));
    }

    static int SafeExit(Process p) { try { return p.ExitCode; } catch { return -1; } }

    void Post(Action a) => _ui.Post(_ => a(), null);

    void SetBusy(bool b)
    {
        if (Busy == b) return;
        Busy = b;
        BusyChanged?.Invoke(b);
    }

    void Write(JsonObject o)
    {
        var p = _proc;
        if (p == null || p.HasExited) throw new InvalidOperationException("Claude isn't running.");
        lock (p)
        {
            p.StandardInput.WriteLine(o.ToJsonString());
            p.StandardInput.Flush();
        }
    }

    public void Send(string text) => Send(JsonValue.Create(text)!);

    /// <summary>A message with content blocks (text and pictures), or a plain string.</summary>
    public void Send(JsonNode content)
    {
        Write(new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = content },
        });
        SetBusy(true);
    }

    /// <summary>Answer a permission question.</summary>
    public void Answer(string requestId, bool allow, JsonObject input, JsonArray? alwaysRules = null, string? denyReason = null)
    {
        var response = allow
            ? new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input.DeepClone() }
            : new JsonObject { ["behavior"] = "deny", ["message"] = denyReason ?? "The user declined this in ForgeControl." };
        // "Always allow": Claude Code saves the suggested rule, so it won't ask about this kind of action again.
        if (allow && alwaysRules != null) response["updatedPermissions"] = alwaysRules.DeepClone();
        Write(new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = requestId, ["response"] = response },
        });
    }

    /// <summary>Stop what Claude is doing (the conversation stays).</summary>
    public void Interrupt()
    {
        try
        {
            Write(new JsonObject
            {
                ["type"] = "control_request",
                ["request_id"] = $"fc-{Interlocked.Increment(ref _nextRequest)}",
                ["request"] = new JsonObject { ["subtype"] = "interrupt" },
            });
        }
        catch { }
    }

    async Task ReadLoop(Process proc)
    {
        try
        {
            while (await proc.StandardOutput.ReadLineAsync() is { } line)
            {
                if (line.Length == 0) continue;
                JsonObject? m;
                try { m = JsonNode.Parse(line) as JsonObject; } catch { continue; }
                if (m != null) Post(() => Handle(m));
            }
        }
        catch { }
    }

    void Handle(JsonObject m)
    {
        switch (m["type"]?.ToString())
        {
            case "system" when m["subtype"]?.ToString() == "init":
                SessionId = m["session_id"]?.ToString() ?? SessionId;
                break;

            case "stream_event":
                // Live text as it's written.
                var ev = m["event"];
                if (ev?["type"]?.ToString() == "content_block_delta" && ev["delta"]?["type"]?.ToString() == "text_delta")
                    TextDelta?.Invoke(ev["delta"]?["text"]?.ToString() ?? "");
                break;

            case "assistant":
                SessionId = m["session_id"]?.ToString() ?? SessionId;
                if (m["parent_tool_use_id"] is JsonValue) break;   // a sub-agent's inner steps: not shown
                foreach (var block in (m["message"]?["content"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    switch (block["type"]?.ToString())
                    {
                        case "text":
                            Text?.Invoke(block["text"]?.ToString() ?? "");
                            break;
                        case "tool_use":
                            ToolUse?.Invoke(block["id"]?.ToString() ?? "", block["name"]?.ToString() ?? "",
                                block["input"] as JsonObject ?? new JsonObject());
                            break;
                    }
                }
                break;

            case "user":
                if (m["parent_tool_use_id"] is JsonValue) break;
                foreach (var block in (m["message"]?["content"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    if (block["type"]?.ToString() != "tool_result") continue;
                    var content = block["content"];
                    var text = content is JsonArray arr
                        ? string.Join("\n", arr.OfType<JsonObject>().Where(c => c["type"]?.ToString() == "text").Select(c => c["text"]?.ToString()))
                        : content?.ToString() ?? "";
                    var err = block["is_error"] is JsonValue iv && iv.TryGetValue<bool>(out var ie) && ie;
                    ToolResult?.Invoke(block["tool_use_id"]?.ToString() ?? "", text, err);
                }
                break;

            case "control_request":
            {
                var req = m["request"] as JsonObject;
                if (req?["subtype"]?.ToString() != "can_use_tool") break;
                var requestId = m["request_id"]?.ToString() ?? "";
                var toolName = req["tool_name"]?.ToString() ?? "";
                var toolInput = req["input"] as JsonObject ?? new JsonObject();
                var suggestions = req["permission_suggestions"] as JsonArray;
                PermissionAsked?.Invoke(requestId, toolName, toolInput, suggestions is { Count: > 0 } ? suggestions : null);
                break;
            }

            case "result":
                SetBusy(false);
                var subtype = m["subtype"]?.ToString() ?? "";
                var flagged = m["is_error"] is JsonValue ev2 && ev2.TryGetValue<bool>(out var b) && b;
                var isError = flagged || subtype.StartsWith("error", StringComparison.Ordinal);
                TurnEnded?.Invoke(isError ? (m["result"]?.ToString() ?? m["subtype"]?.ToString()) : null);
                break;
        }
    }

    public void Dispose()
    {
        var p = _proc;
        _proc = null;
        if (p == null) return;
        try { p.StandardInput.Close(); } catch { }
        try { if (!p.WaitForExit(1500)) p.Kill(entireProcessTree: true); } catch { }
        p.Dispose();
    }
}
