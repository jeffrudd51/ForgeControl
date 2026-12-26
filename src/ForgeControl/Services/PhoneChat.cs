using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.Views;

namespace ForgeControl.Services;

/// <summary>One line of the phone's Claude chat. Kind: you, claude, tool, ask, info, error. State: claude live|done;
/// tool running|done|failed; ask waiting|allowed|denied|gone.</summary>
public sealed record PhoneChatItem(int Id, string Kind, string Text, string? Detail, string? State);
public sealed record PhoneChatView(int Rev, bool Busy, string Status, List<PhoneChatItem> Items);
public sealed record PhoneChatSend(string? Text, List<string>? Photos);
public sealed record PhoneChatAnswer(int Id, bool Allow);

/// <summary>
/// The Claude chat on the phone and iPad page: its own Claude Code conversation on the server, separate from the PC's
/// Claude panel, so the two never talk over each other. Everything here runs on the UI thread (the session raises its
/// events there); the web page reads it with <see cref="View"/> and waits for a change with <see cref="Waiter"/>.
/// It never runs trusted: anything that acts on a printer still asks, and the question shows on the phone.
/// </summary>
public static class PhoneChat
{
    sealed class Item
    {
        public int Id;
        public string Kind = "", Text = "";
        public string? Detail, State, RequestId;
        public JsonObject? Input;
    }

    sealed record Saved(string? SessionId, List<PhoneChatItem> Items);

    static readonly List<Item> Items = new();
    static readonly Dictionary<string, Item> Tools = new();
    static ClaudeSession? _session;
    static Item? _live;
    static int _rev = 1, _nextId;
    static string _status = "Ready";
    static string? _sessionId;
    static bool _loaded;
    static TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    const int MaxItems = 300, MaxPhotos = 4, MaxPhotoBytes = 10 * 1024 * 1024;

    static string ChatFile => Path.Combine(ClaudeWorkspace.Folder, "phone-chat.json");
    static string PhotoFolder => Path.Combine(ClaudeWorkspace.Folder, "phone-photos");

    static string Model => App.Settings.ClaudeModel is { Length: > 0 } m ? m : "opus";
    static string Effort => App.Settings.ClaudeEffort is { Length: > 0 } e ? e : "high";
    static bool Auto => !App.Settings.ClaudeAskAll;

    const string PhonePrompt = " The person is writing from the ForgeControl page on their phone or iPad, not at the PC: they " +
        "can't see the PC's screen or its windows, and a narrow screen shows your reply, so keep answers short and plain. " +
        "Photos they send are saved on this PC; the message gives each one's path, so tools that take a picture can use it.";

    /// <summary>Completes at the next change.</summary>
    public static Task Waiter { get { Load(); return _changed.Task; } }

    public static PhoneChatView View()
    {
        Load();
        return new(_rev, _session?.Busy == true, _status,
                   Items.Select(i => new PhoneChatItem(i.Id, i.Kind, i.Text, i.Detail, i.State)).ToList());
    }

    static void Changed(bool save = false)
    {
        _rev++;
        var t = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        t.TrySetResult();
        if (save) Save();
    }

    static Item Add(string kind, string text, string? detail = null, string? state = null)
    {
        var i = new Item { Id = ++_nextId, Kind = kind, Text = text, Detail = detail, State = state };
        Items.Add(i);
        if (Items.Count > MaxItems) Items.RemoveRange(0, Items.Count - MaxItems);
        return i;
    }

    static void Info(string text, bool error = false) { Add(error ? "error" : "info", text); Changed(); }

    // ---- what the phone sends ----------------------------------------------------------------------------------------

    /// <summary>A message with up to four photos (data: URLs). Null when sent, else why not.</summary>
    /// <param name="prompt">What Claude gets instead of the text shown in the chat.</param>
    public static string? Send(PhoneChatSend r, string? who, string? prompt = null)
    {
        Load();
        var text = (r.Text ?? "").Trim();
        var photos = r.Photos ?? new();
        if (text.Length == 0 && photos.Count == 0) return "Type a message or add a photo.";
        if (photos.Count > MaxPhotos) return $"Up to {MaxPhotos} photos at a time.";
        if (_session is { Busy: true }) return "Claude is still working: wait, or tap Stop first.";

        var saved = new List<(string Path, string Media, string Data)>();
        foreach (var p in photos)
        {
            if (Photo(p) is not { } ph) return "That photo couldn't be read. Try another, or a smaller one.";
            saved.Add(ph);
        }
        if (!EnsureSession()) return null;   // the reason is in the chat

        var content = new JsonArray();
        var words = prompt ?? (text.Length > 0 ? text : "Here's a photo.");
        if (saved.Count > 0)
            words += "\n\n" + string.Join("\n", saved.Select((s, n) => $"(Photo {n + 1} from the phone, saved at {s.Path})"));
        content.Add(new JsonObject { ["type"] = "text", ["text"] = words });
        foreach (var s in saved)
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = s.Media, ["data"] = s.Data },
            });
        try { _session!.Send(content); }
        catch (Exception e) { Info("Couldn't send: " + e.Message, true); return null; }

        Add("you", text, saved.Count switch { 0 => null, 1 => "📷 1 photo", var n => $"📷 {n} photos" });
        _status = "Working…";
        Log.Info($"Phone ({who ?? "?"}): Claude chat message" + (saved.Count > 0 ? $" with {saved.Count} photo(s)" : ""));
        Changed(save: true);
        return null;
    }

    /// <summary>A data: URL → the saved file, its media type and the base64 (a picture only, at most 10 MB).</summary>
    static (string Path, string Media, string Data)? Photo(string dataUrl)
    {
        var m = Regex.Match(dataUrl, @"^data:(image/(?:jpeg|png|webp|gif));base64,([A-Za-z0-9+/=]+)$");
        if (!m.Success) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(m.Groups[2].Value); } catch { return null; }
        if (bytes.Length == 0 || bytes.Length > MaxPhotoBytes) return null;
        var media = m.Groups[1].Value;
        var ext = media switch { "image/png" => ".png", "image/webp" => ".webp", "image/gif" => ".gif", _ => ".jpg" };
        Directory.CreateDirectory(PhotoFolder);
        var path = Path.Combine(PhotoFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}{ext}");
        File.WriteAllBytes(path, bytes);
        try
        {
            // The same size as the photo tools measure in (see Photos), with the one sent kept beside it for close-ups.
            var seen = Photos.Keep(path, PhotoFolder);
            File.Delete(path);
            return (seen, "image/jpeg", Convert.ToBase64String(File.ReadAllBytes(seen)));
        }
        catch (Exception e) { Log.Warn("Phone chat: the photo is kept as sent", e); }
        return (path, media, m.Groups[2].Value);
    }

    public static string? Answer(PhoneChatAnswer r, string? who)
    {
        var card = Items.FirstOrDefault(i => i.Id == r.Id && i.Kind == "ask");
        if (card == null || card.State != "waiting") return "That question has already been answered.";
        if (_session is not { Running: true } s) { card.State = "gone"; Changed(true); return "Claude has stopped; send a new message."; }
        try { s.Answer(card.RequestId!, r.Allow, card.Input ?? new JsonObject()); }
        catch (Exception e) { return "Couldn't answer: " + e.Message; }
        card.State = r.Allow ? "allowed" : "denied";
        _status = "Working…";
        Log.Info($"Phone ({who ?? "?"}): {(r.Allow ? "allowed" : "denied")} Claude: {card.Text}");
        Changed(true);
        return null;
    }

    public static void Stop()
    {
        if (_session is not { Busy: true } s) return;
        s.Interrupt();
        Info("Stopped.");
    }

    public static void NewChat()
    {
        Load();
        _session?.Dispose();
        _session = null;
        _sessionId = null;
        _live = null;
        Items.Clear();
        Tools.Clear();
        _status = "Ready";
        try { File.Delete(ChatFile); } catch { }
        Changed();
    }

    // ---- the session ---------------------------------------------------------------------------------------------------

    static bool EnsureSession()
    {
        // Model, effort or asking changed in Settings since it started: start again, keeping the conversation.
        if (_session is { Running: true, Busy: false } running && running.Options != $"{Model}|{Effort}|{Auto}|False")
        {
            _sessionId = running.SessionId ?? _sessionId;
            _session = null;
            running.Dispose();
        }
        if (_session is { Running: true }) return true;
        _session?.Dispose();
        var s = new ClaudeSession();
        s.TextDelta += t =>
        {
            if (_session != s) return;
            _live ??= Add("claude", "", state: "live");
            _live.Text += t;
            Changed();
        };
        s.Text += t =>
        {
            if (_session != s) return;
            if (s.SessionId != null) _sessionId = s.SessionId;
            var clean = Tidy(t);
            if (_live != null) { _live.Text = clean; _live.State = "done"; _live = null; }
            else if (clean.Length > 0) Add("claude", clean, state: "done");
            Changed(true);
        };
        s.ToolUse += (id, name, input) =>
        {
            if (_session != s) return;
            _live = null;
            Tools[id] = Add("tool", ClaudePanel.Describe(name, input), state: "running");
            Changed();
        };
        s.ToolResult += (id, _, error) =>
        {
            if (_session != s || !Tools.Remove(id, out var t)) return;
            t.State = error ? "failed" : "done";
            Changed();
        };
        s.PermissionAsked += (requestId, tool, input, _) =>
        {
            if (_session != s) return;
            _live = null;
            var (heading, detail) = ClaudePanel.PermissionText(tool, input);
            var card = Add("ask", heading, detail.Length > 1500 ? detail[..1500] + "…" : detail, "waiting");
            card.RequestId = requestId;
            card.Input = input;
            _status = "Waiting for you";
            Changed(true);
        };
        s.TurnEnded += error =>
        {
            if (_session != s) return;
            _live = null;
            if (s.SessionId != null) _sessionId = s.SessionId;
            foreach (var t in Tools.Values) t.State = "done";
            Tools.Clear();
            if (error != null) Add("error", ClaudePanel.ShortError(error));
            _status = "Ready";
            Changed(true);
        };
        s.BusyChanged += busy => { if (_session == s) { _status = busy ? "Working…" : "Ready"; Changed(); } };
        s.Exited += reason =>
        {
            if (_session != s) return;
            _session = null;
            _live = null;
            foreach (var i in Items.Where(i => i.Kind == "ask" && i.State == "waiting")) i.State = "gone";
            var resumeFailed = _sessionId != null && s.SessionId == null;
            if (resumeFailed) { _sessionId = null; Add("info", "Couldn't continue the last conversation; send it again to start a new one."); }
            else Add("error", ClaudePanel.ShortError(reason));
            _status = "Stopped";
            Changed(true);
        };
        try
        {
            var mcp = ClaudeWorkspace.Prepare(App.Settings);
            var rules = ClaudeWorkspace.WritePermissions(App.Settings, trusted: false, file: "phone-permissions.json");
            s.Start(ClaudeWorkspace.Folder, ClaudeWorkspace.SystemPrompt + PhonePrompt, mcp, ClaudeWorkspace.ExtraDirs(App.Settings),
                    _sessionId, Model, Effort, Auto, rules, trusted: false);
            _session = s;
            return true;
        }
        catch (Exception e)
        {
            Info(e.Message, error: true);
            return false;
        }
    }

    /// <summary>Plain text: Markdown markers that would show as clutter go (bold stays, the page draws it).</summary>
    static string Tidy(string s)
    {
        s = Regex.Replace(s, @"^```\w*\s*$", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"^#{1,6}\s+", "", RegexOptions.Multiline);
        return Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
    }

    // ---- kept across a restart ----------------------------------------------------------------------------------------

    static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(ChatFile)) return;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(ChatFile));
            if (saved == null) return;
            _sessionId = saved.SessionId;
            foreach (var i in saved.Items)
                Items.Add(new Item
                {
                    Id = ++_nextId, Kind = i.Kind, Text = i.Text, Detail = i.Detail,
                    // A question or a step from before the restart can't be answered or finish any more.
                    State = i.State switch { "waiting" => "gone", "running" => "done", "live" => "done", var x => x },
                });
        }
        catch (Exception e) { Log.Warn("Phone chat: couldn't read the saved chat", e); }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(ClaudeWorkspace.Folder);
            var saved = new Saved(_sessionId, Items.Select(i => new PhoneChatItem(i.Id, i.Kind, i.Text, i.Detail, i.State)).ToList());
            var tmp = ChatFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(saved), new UTF8Encoding(false));
            File.Move(tmp, ChatFile, overwrite: true);
        }
        catch (Exception e) { Log.Warn("Phone chat: couldn't save the chat", e); }
    }

    public static void Shutdown() => _session?.Dispose();
}
