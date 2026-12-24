using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

public abstract class ChatItem : ObservableObject { }

public sealed class UserItem(string text, IReadOnlyList<PhotoItem>? photos = null) : ChatItem
{
    public string Text { get; } = text;
    public IReadOnlyList<PhotoItem> Photos { get; } = photos ?? [];
    public bool HasText => Text.Length > 0;
}

/// <summary>A photo in a message, or waiting to be sent with the next one.</summary>
public sealed record PhotoItem(string Path, ImageSource? Picture);

public sealed class AssistantItem : ChatItem
{
    string _text = "";
    public string Text { get => _text; set => Set(ref _text, value); }
    public bool Live { get; set; } = true;
}

public sealed class ToolItem : ChatItem
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    string _output = "", _icon = "";
    Brush _iconBrush = Colors2.Gray;
    bool _expanded;
    public string Output { get => _output; set => Set(ref _output, value); }
    public string Icon { get => _icon; set => Set(ref _icon, value); }
    public Brush IconBrush { get => _iconBrush; set => Set(ref _iconBrush, value); }
    public bool Expanded { get => _expanded; set => Set(ref _expanded, value); }
    // A sculpt attempt's preview (front, side, top, three-quarter), shown under the line so you watch it take shape.
    string? _picturePath;
    ImageSource? _picture;
    public string? PicturePath { get => _picturePath; set => Set(ref _picturePath, value); }
    public ImageSource? Picture { get => _picture; set => Set(ref _picture, value); }
}

public sealed class PermissionItem : ChatItem
{
    public string Heading { get; init; } = "";
    public string Detail { get; init; } = "";
    bool _answered;
    string _outcome = "";
    public bool Answered { get => _answered; set => Set(ref _answered, value); }
    public string Outcome { get => _outcome; set => Set(ref _outcome, value); }
    public RelayCommand? AllowCommand { get; set; }
    public RelayCommand? AlwaysCommand { get; set; }
    public RelayCommand? DenyCommand { get; set; }
    public bool CanAlways { get; init; }
    public string AlwaysTip { get; init; } = "";
}

public sealed class InfoItem(string text, Brush brush) : ChatItem
{
    public string Text { get; } = text;
    public Brush Brush { get; } = brush;
}

/// <summary>
/// Claude next to the printers: a conversation with Claude Code running on this PC, which can read the
/// printers, the Gallery, photos and logs, and asks (here, with Allow / Deny) before doing anything else.
/// </summary>
public partial class ClaudePanel : UserControl
{
    readonly ObservableCollection<ChatItem> _items = new();
    readonly Dictionary<string, ToolItem> _tools = new();
    ClaudeSession? _session;
    AssistantItem? _live;
    bool _resume = true;

    public event Action? CloseRequested;

    public ClaudePanel()
    {
        InitializeComponent();
        if (App.Settings.ClaudeTrustAlways) TrustOn(always: true, quiet: true);
        Items.ItemsSource = _items;
        PhotoStrip.ItemsSource = _photos;
        PreviewDragOver += Photos_DragOver;
        PreviewDrop += Photos_Drop;
        CommandManager.AddPreviewExecutedHandler(Input, Input_Paste);
        CommandManager.AddPreviewCanExecuteHandler(Input, Input_CanPaste);
        _items.CollectionChanged += (_, _) =>
        {
            Hint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ScrollToEnd();
        };
        SetStatus(App.Settings.ClaudeSessionId != null ? "Your last conversation continues when you send a message" : "Ready");
        Restore();
        _items.CollectionChanged += (_, _) => SaveSoon();

        // Not installed or not signed in: show the setup box instead of the chat.
        Setup.StatusChanged += s =>
        {
            if (s.State == ClaudeState.Checking) return;
            var ready = s.State == ClaudeState.SignedIn;
            SetupArea.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            Scroll.Visibility = InputArea.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
            if (!ready) SetStatus("Not set up");
            else if (StatusText.Text == "Not set up") SetStatus("Ready");
        };
        IsVisibleChanged += async (_, e) => { if (e.NewValue is true && Setup.Status.State != ClaudeState.SignedIn) await Setup.RefreshAsync(); };
    }

    void ScrollToEnd() => Dispatcher.BeginInvoke(() => Scroll.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Background);

    void SetStatus(string s) => StatusText.Text = s;

    public void FocusInput() => Dispatcher.BeginInvoke(() => Input.Focus(), System.Windows.Threading.DispatcherPriority.Input);

    // ---- session -------------------------------------------------------------------------

    static string Model => App.Settings.ClaudeModel is { Length: > 0 } m ? m : "opus";
    static string Effort => App.Settings.ClaudeEffort is { Length: > 0 } e ? e : "high";
    static bool Auto => !App.Settings.ClaudeAskAll;

    // ---- trust for this session -----------------------------------------------------------------

    /// <summary>The person's Trust switch: no Allow cards for 3 hours (or until a new chat), or until it's turned off
    /// (kept across new chats and restarts).</summary>
    DateTime? _trustUntil;
    bool _trustAlways;
    System.Windows.Threading.DispatcherTimer? _trustTimer;
    public static readonly TimeSpan TrustFor = TimeSpan.FromHours(3);
    bool Trusted => _trustAlways || _trustUntil > DateTime.Now;

    /// <summary>Off: pick 3 hours or until turned off. On: turns it off.</summary>
    void Trust_Click(object sender, RoutedEventArgs e)
    {
        if (_trustAlways || _trustUntil != null) { TrustOff(); return; }
        TrustToggle.IsChecked = false;   // on only once a choice is made
        var menu = new ContextMenu { PlacementTarget = TrustToggle, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var hours = new MenuItem { Header = "For 3 hours" };
        hours.Click += (_, _) => TrustOn(always: false);
        var always = new MenuItem { Header = "Until I turn it off" };
        always.Click += (_, _) => TrustOn(always: true);
        menu.Items.Add(hours);
        menu.Items.Add(always);
        menu.IsOpen = true;
    }

    void TrustOn(bool always, bool quiet = false)
    {
        _trustAlways = always;
        _trustUntil = always ? null : DateTime.Now + TrustFor;
        TrustToggle.IsChecked = true;
        TrustText.Text = always ? "Trusted" : $"Trusted until {_trustUntil:h:mm tt}";
        if (App.Settings.ClaudeTrustAlways != always) { App.Settings.ClaudeTrustAlways = always; App.Settings.Save(); }
        if (!always)
        {
            _trustTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _trustTimer.Tick -= TrustTick;
            _trustTimer.Tick += TrustTick;
            _trustTimer.Start();
        }
        if (quiet) return;
        Info((always ? "Trusted until you turn it off" : $"Trusted until {_trustUntil:h:mm tt}") +
             ": Claude acts without asking, raw G-code and printer commands included" +
             (_session is { Busy: true } ? " (from your next message)" : "") + ". It still only does what you ask in the chat." +
             (always ? " It stays on for new chats and after a restart; click Trusted to turn it off." : " Turn Trust off any time."));
        Log.Info(always ? "Claude panel: trusted until turned off" : $"Claude panel: trusted until {_trustUntil:HH:mm}");
    }

    void TrustOff()
    {
        var was = _trustAlways || _trustUntil != null;
        _trustAlways = false;
        _trustUntil = null;
        _trustTimer?.Stop();
        TrustToggle.IsChecked = false;
        TrustText.Text = "Trust";
        if (App.Settings.ClaudeTrustAlways) { App.Settings.ClaudeTrustAlways = false; App.Settings.Save(); }
        if (was)
        {
            Info("Trust is off: Claude asks again before printer commands" + (_session is { Busy: true } ? " (from your next message)." : "."));
            Log.Info("Claude panel: trust off");
        }
    }

    void TrustTick(object? sender, EventArgs e)
    {
        if (_trustUntil != null && !Trusted) TrustOff();
    }

    bool EnsureSession()
    {
        // Settings changed since it started (model, effort, asking, trust): start again, continuing the same conversation.
        if (_session is { Running: true, Busy: false } running && running.Options != $"{Model}|{Effort}|{Auto}|{Trusted}")
        {
            if (running.SessionId != null) { App.Settings.ClaudeSessionId = running.SessionId; _resume = true; }
            var old = running;
            _session = null;
            old.Dispose();
        }
        if (_session is { Running: true }) return true;
        _session?.Dispose();
        var s = new ClaudeSession();
        s.TextDelta += OnDelta;
        s.Text += OnText;
        s.ToolUse += OnToolUse;
        s.ToolResult += OnToolResult;
        s.PermissionAsked += OnPermission;
        s.TurnEnded += OnTurnEnded;
        s.BusyChanged += busy =>
        {
            StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            SetStatus(busy ? "Working…" : "Ready");
        };
        s.Exited += reason =>
        {
            if (_session != s) return;
            var resumeFailed = _resume && App.Settings.ClaudeSessionId != null && s.SessionId == null;
            Info(resumeFailed ? "Couldn't continue the last conversation; starting a new one." : ShortError(reason), !resumeFailed);
            if (resumeFailed) { App.Settings.ClaudeSessionId = null; App.Settings.Save(); }
            _session = null;
            SetStatus("Stopped");
        };
        try
        {
            var mcp = ClaudeWorkspace.Prepare(App.Settings);
            var resumeId = _resume ? App.Settings.ClaudeSessionId : null;
            var rules = ClaudeWorkspace.WritePermissions(App.Settings, Trusted);
            s.Start(ClaudeWorkspace.Folder, ClaudeWorkspace.SystemPrompt, mcp, ClaudeWorkspace.ExtraDirs(App.Settings), resumeId,
                    Model, Effort, Auto, rules, Trusted);
            _session = s;
            if (resumeId != null) Info(Continuing);
            return true;
        }
        catch (Exception e)
        {
            Info(PlainError.Text(e), error: true);
            return false;
        }
    }

    internal static string ShortError(string reason)
    {
        if (reason.Contains("login", StringComparison.OrdinalIgnoreCase) || reason.Contains("auth", StringComparison.OrdinalIgnoreCase))
            return "Claude isn't signed in on this PC. Open a terminal, run \"claude\", sign in, then try again.";
        var first = reason.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? reason;
        return first.Length > 300 ? first[..300] + "…" : first;
    }

    void Info(string text, bool error = false) =>
        _items.Add(new InfoItem(text, error ? Colors2.Red : (Brush)FindResource("TextFillColorSecondaryBrush")));

    // ---- what Claude sends back -------------------------------------------------------

    void OnDelta(string text)
    {
        if (_live == null) { _live = new AssistantItem(); _items.Add(_live); }
        _live.Text += text;
        ScrollToEnd();
    }

    void OnText(string text)
    {
        if (_session?.SessionId is { } id && id != App.Settings.ClaudeSessionId) { App.Settings.ClaudeSessionId = id; App.Settings.Save(); }
        var clean = Tidy(text);
        if (_live != null) { _live.Text = clean; _live.Live = false; _live = null; }
        else if (clean.Length > 0) _items.Add(new AssistantItem { Text = clean, Live = false });
        ScrollToEnd();
        SaveSoon();
    }

    /// <summary>Plain text for a narrow panel: drop Markdown markers that would show as clutter.</summary>
    static string Tidy(string s)
    {
        s = Regex.Replace(s, @"^```\w*\s*$", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"\*\*(.+?)\*\*", "$1");
        s = Regex.Replace(s, @"(?<!`)`([^`\n]+)`(?!`)", "$1");
        s = Regex.Replace(s, @"^#{1,6}\s+", "", RegexOptions.Multiline);
        return Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
    }

    void OnToolUse(string id, string name, JsonObject input)
    {
        _live = null;
        var item = new ToolItem { Id = id, Title = Describe(name, input) };
        _tools[id] = item;
        _items.Add(item);
    }

    void OnToolResult(string id, string output, bool error)
    {
        if (!_tools.TryGetValue(id, out var t)) return;
        t.Output = output.Length > 8000 ? output[..8000] + "\n…" : output;
        Done(t, error);
        if (!error) ShowPicture(t, id, output);
        SaveSoon();
    }

    // ---- sculpt pictures ----------------------------------------------------------------------------------------------

    static string PicturesFolder => Path.Combine(AppSettings.LocalFolder, "claude-chat-pictures");

    /// <summary>
    /// A sculpt's preview picture under its line. Copied first: the next attempt overwrites the same file, and each
    /// line keeps the attempt it made.
    /// </summary>
    void ShowPicture(ToolItem t, string id, string output)
    {
        if (PreviewIn(output) is not { } preview || !File.Exists(preview)) return;
        try
        {
            Directory.CreateDirectory(PicturesFolder);
            var copy = Path.Combine(PicturesFolder, Regex.Replace(id, @"[^\w-]", "_") + ".png");
            File.Copy(preview, copy, true);
            t.PicturePath = copy;
            t.Picture = LoadPicture(copy);
            ScrollToEnd();
        }
        catch (Exception e) { Log.Warn("Claude panel: couldn't show the sculpt picture", e); }
    }

    /// <summary>The preview picture a sculpt's result names (see Sculpt.Describe), or null.</summary>
    public static string? PreviewIn(string output) =>
        Regex.Match(output, @"^Preview: (.+?\.png) \(", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;

    static ImageSource? LoadPicture(string path)
    {
        if (!File.Exists(path)) return null;
        var b = new System.Windows.Media.Imaging.BitmapImage();
        b.BeginInit();
        b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;   // the file isn't held open
        b.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
        b.DecodePixelWidth = 720;
        b.UriSource = new Uri(path);
        b.EndInit();
        b.Freeze();
        return b;
    }

    /// <summary>Opens the picture full size (a click on it).</summary>
    void Picture_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext switch { ToolItem t => t.PicturePath, PhotoItem ph => ph.Path, _ => null } is { } p && File.Exists(p))
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn("Claude panel: couldn't open the picture", ex); }
    }

    /// <summary>Pictures no line in the chat shows any more.</summary>
    static void PrunePictures(IEnumerable<string?> kept)
    {
        try
        {
            if (!Directory.Exists(PicturesFolder)) return;
            var keep = kept.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(PicturesFolder, "*.png"))
                if (!keep.Contains(f)) File.Delete(f);
        }
        catch (Exception e) { Log.Warn("Claude panel: couldn't tidy the chat pictures", e); }
    }

    /// <summary>A tool's finished mark: a cross when it failed, a tick otherwise.</summary>
    static void Done(ToolItem t, bool error)
    {
        t.Icon = error ? "" : "";
        t.IconBrush = error ? Colors2.Red : Colors2.Green;
    }

    // ---- kept across restarts (an update, a reboot) -------------------------------------------------

    /// <summary>What the panel showed, so the conversation that continues after a restart is still on screen.</summary>
    sealed record SavedItem(string Kind, string Text, string? Output = null, bool Error = false, bool Done = false, string? Picture = null, List<string>? Photos = null);
    sealed record SavedChat(string? SessionId, List<SavedItem> Items);

    static string ChatPath => Path.Combine(AppSettings.LocalFolder, "claude-chat.json");
    const int KeepItems = 300;
    const string Continuing = "Continuing your last conversation.";
    System.Windows.Threading.DispatcherTimer? _saveTimer;

    void SaveSoon()
    {
        if (_saveTimer == null)
        {
            _saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveChat(); };
        }
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void SaveChat()
    {
        try
        {
            var items = _items.Select(i => i switch
            {
                UserItem u => new SavedItem("you", u.Text, Photos: u.Photos.Count == 0 ? null : u.Photos.Select(p => p.Path).ToList()),
                AssistantItem a when a.Text.Length > 0 => new SavedItem("claude", a.Text),
                ToolItem t => new SavedItem("tool", t.Title, t.Output, t.IconBrush == Colors2.Red, t.Icon.Length > 0, t.PicturePath),
                PermissionItem p when p.Answered => new SavedItem("info", $"{p.Heading} {p.Outcome}"),
                InfoItem n when n.Text != Continuing => new SavedItem("info", n.Text, Error: n.Brush == Colors2.Red),
                _ => null,
            }).OfType<SavedItem>().TakeLast(KeepItems).ToList();
            var id = _session?.SessionId ?? App.Settings.ClaudeSessionId;
            File.WriteAllText(ChatPath, System.Text.Json.JsonSerializer.Serialize(new SavedChat(id, items)));
            PrunePictures(items.Select(i => i.Picture));
        }
        catch (Exception e) { Log.Warn("Claude panel: couldn't save the chat", e); }
    }

    /// <summary>The last conversation's messages, when it's the one that continues.</summary>
    void Restore()
    {
        try
        {
            if (App.Settings.ClaudeSessionId is not { } id || !File.Exists(ChatPath)) return;
            var saved = System.Text.Json.JsonSerializer.Deserialize<SavedChat>(File.ReadAllText(ChatPath));
            if (saved?.SessionId != id) return;
            foreach (var s in saved.Items)
                switch (s.Kind)
                {
                    case "you": _items.Add(new UserItem(s.Text, s.Photos?.Where(File.Exists).Select(PhotoAt).ToList())); break;
                    case "claude": _items.Add(new AssistantItem { Text = s.Text, Live = false }); break;
                    case "tool":
                        var t = new ToolItem { Title = s.Text, Output = s.Output ?? "", PicturePath = s.Picture };
                        if (s.Picture != null)
                            try { t.Picture = LoadPicture(s.Picture); } catch (Exception e) { Log.Warn("Claude panel: couldn't load a chat picture", e); }
                        if (s.Done) Done(t, s.Error);
                        _items.Add(t);
                        break;
                    default: Info(s.Text, s.Error); break;
                }
        }
        catch (Exception e) { Log.Warn("Claude panel: couldn't read the saved chat", e); }
    }

    /// <summary>One readable line for a tool call.</summary>
    internal static string Describe(string name, JsonObject input)
    {
        string? S(string k) => input[k]?.ToString();
        string F(string? path) => path == null ? "" : Path.GetFileName(path.TrimEnd('\\', '/'));
        return name switch
        {
            "Bash" or "PowerShell" => S("description") is { Length: > 0 } d ? d : Trim(S("command") ?? ""),
            "Read" => $"Read {F(S("file_path"))}",
            "Write" => $"Wrote {F(S("file_path"))}",
            "Edit" or "MultiEdit" => $"Edited {F(S("file_path"))}",
            "Glob" => $"Looked for {S("pattern")}",
            "Grep" => $"Searched for \"{S("pattern")}\"",
            "WebFetch" => $"Opened {S("url")}",
            "WebSearch" => $"Searched the web: {S("query")}",
            "TodoWrite" => "Updated its to-do list",
            "Task" or "Agent" => $"Asked a helper: {S("description")}",
            "mcp__forgecontrol__slice_model" => $"Sliced {F(S("model_path"))} for {S("printer")}",
            "mcp__forgecontrol__slicer_presets" => "Looked at the slicer presets",
            "mcp__forgecontrol__open_in_slicer" => $"Opened {F(S("path"))} in the Slicer tab",
            "mcp__forgecontrol__sculpt" => $"Sculpted {S("name")}",
            "mcp__forgecontrol__generate_picture" => $"Drew a picture of {S("name")}",
            "mcp__forgecontrol__model_from_picture" => $"Made a 3D model of {S("name")}",
            "mcp__forgecontrol__resize_model" => $"Resized {F(S("model"))} to {S("height_mm")} mm",
            "mcp__forgecontrol__design_commands" => "Looked at the Design tab's commands",
            "mcp__forgecontrol__design" => $"Designed in the Design tab ({(input["steps"] as JsonArray)?.Count ?? 0} steps)",
            "mcp__forgecontrol__design_new" => "Started a new design",
            "mcp__forgecontrol__design_picture" => "Looked at the design",
            "mcp__forgecontrol__photo_zoom" => $"Looked closer at {F(S("photo"))}",
            "mcp__forgecontrol__measure_photo" => $"Measured {F(S("photo"))}",
            "mcp__forgecontrol__design_to_prepare" => "Sent the design to Prepare",
            _ when name.StartsWith("mcp__") => name.Split("__").Last().Replace('_', ' '),
            _ => name,
        };
    }

    static string Trim(string s)
    {
        s = s.Replace("\r", "").Split('\n')[0];
        return s.Length > 90 ? s[..90] + "…" : s;
    }

    /// <summary>A permission question in words: the heading and what exactly would run or change.</summary>
    internal static (string Heading, string Detail) PermissionText(string tool, JsonObject input)
    {
        var detail = tool is "Bash" or "PowerShell" ? input["command"]?.ToString() ?? ""
                   : input["file_path"]?.ToString() is { } fp ? fp + (input["content"] != null ? "\n(new file content)" : "")
                   : input.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        var heading = tool switch
        {
            "Bash" or "PowerShell" => "Claude wants to run a command:",
            "Write" => "Claude wants to write a file:",
            "Edit" or "MultiEdit" => "Claude wants to change a file:",
            _ => $"Claude wants to use {Describe(tool, input)}:",
        };
        if ((tool is "Bash" or "PowerShell") && input["description"]?.ToString() is { Length: > 0 } why) heading = $"Claude wants to: {why}";
        return (heading, detail);
    }

    void OnPermission(string requestId, string tool, JsonObject input, JsonArray? suggestions)
    {
        _live = null;
        var (heading, detail) = PermissionText(tool, input);
        suggestions = ClaudeRules.Broaden(suggestions);
        // What "Always allow" would save, in words: e.g. "PowerShell: Get-Content *"
        var rules = suggestions?.OfType<JsonObject>().SelectMany(s => (s["rules"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            .Select(r => $"{r["toolName"]}{(r["ruleContent"] is { } rc ? $": {rc}" : "")}").ToList() ?? new();
        var card = new PermissionItem
        {
            Heading = heading,
            Detail = detail,
            CanAlways = suggestions != null,
            AlwaysTip = rules.Count > 0 ? "Don't ask again for:\n" + string.Join("\n", rules) : "Don't ask again for this kind of action",
        };
        card.AllowCommand = new RelayCommand(() => AnswerPermission(card, requestId, true, input));
        card.AlwaysCommand = new RelayCommand(() => AnswerPermission(card, requestId, true, input, suggestions));
        card.DenyCommand = new RelayCommand(() => AnswerPermission(card, requestId, false, input));
        _items.Add(card);
        SetStatus("Waiting for you");
        Window.GetWindow(this)?.Activate();
    }

    void AnswerPermission(PermissionItem card, string requestId, bool allow, JsonObject input, JsonArray? always = null)
    {
        if (card.Answered) return;
        try
        {
            _session?.Answer(requestId, allow, input, always);
            card.Answered = true;
            card.Outcome = !allow ? "✗ Denied" : always != null ? "✓ Allowed (won't ask again for this)" : "✓ Allowed";
            SetStatus("Working…");
            SaveSoon();
        }
        catch (Exception e) { Info("Couldn't answer: " + PlainError.Text(e), true); }
    }

    void OnTurnEnded(string? error)
    {
        _live = null;
        if (error != null) Info(ShortError(error), true);
        SetStatus("Ready");
        SaveSoon();
    }

    // ---- your side -----------------------------------------------------------------------

    void Send()
    {
        var text = Input.Text.Trim();
        if (text.Length == 0 && _photos.Count == 0) return;
        if (_session is { Busy: true }) { Info("Claude is still working: wait, or press Stop first."); return; }
        if (!EnsureSession()) return;
        try
        {
            if (_photos.Count == 0) _session!.Send(text);
            else _session!.Send(WithPhotos(text, _photos.Select(p => p.Path).ToList()));
            _items.Add(new UserItem(text, _photos.ToList()));
            Input.Clear();
            _photos.Clear();
        }
        catch (Exception e) { Info("Couldn't send: " + PlainError.Text(e), true); }
    }

    // ---- photos with a message ---------------------------------------------------------------

    public const int MaxPhotos = 6;
    readonly ObservableCollection<PhotoItem> _photos = new();

    static PhotoItem PhotoAt(string path)
    {
        try { return new PhotoItem(path, LoadPicture(path)); }
        catch (Exception e) { Log.Warn("Claude panel: couldn't show a photo", e); return new PhotoItem(path, null); }
    }

    /// <summary>The message as Claude gets it: the words, where each photo is kept (the photo tools need that), and the photos.</summary>
    internal static JsonArray WithPhotos(string text, IReadOnlyList<string> photos)
    {
        var words = (text.Length > 0 ? text : photos.Count == 1 ? "Here's a photo." : "Here are some photos.") + "\n\n" +
                    string.Join("\n", photos.Select((p, n) => $"(Photo {n + 1}, saved at {p})"));
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = words });
        foreach (var p in photos) content.Add(Photos.Block(p));
        return content;
    }

    internal void AddPhotos(IEnumerable<string> files)
    {
        foreach (var f in files) AddPhoto(() => Photos.Keep(f));
        FocusInput();
    }

    void AddPhoto(Func<string> keep)
    {
        if (_photos.Count >= MaxPhotos) { PhotoNote($"Up to {MaxPhotos} photos in one message."); return; }
        try { _photos.Add(PhotoAt(keep())); PhotoNote(null); }
        catch (Exception e) { Log.Info("Claude panel: photo not added: " + e.Message); PhotoNote(e.Message); }
    }

    /// <summary>Why a photo wasn't added, beside the message box (not in the chat: nothing was said yet).</summary>
    void PhotoNote(string? text)
    {
        PhotoNoteText.Text = text ?? "";
        PhotoNoteText.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void AddPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Photos.Filter, Multiselect = true, Title = "Photos for Claude" };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) AddPhotos(dlg.FileNames);
    }

    void RemovePhoto_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PhotoItem p) _photos.Remove(p);
        PhotoNote(null);
    }

    /// <summary>Ctrl+V with a picture, or picture files, on the clipboard; text pastes as always.</summary>
    void Input_Paste(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste) return;
        try
        {
            if (Clipboard.ContainsText()) return;
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().OfType<string>().Where(Photos.IsPicture).ToList();
                if (files.Count == 0) return;
                e.Handled = true;
                AddPhotos(files);
            }
            else if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } picture)
            {
                e.Handled = true;
                // A copied screenshot often says it's see-through everywhere: its colours are what counts.
                AddPhoto(() => Photos.Keep(new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0)));
            }
        }
        catch (Exception ex) { Log.Warn("Claude panel: couldn't paste", ex); PhotoNote("That couldn't be pasted: " + ex.Message); }
    }

    void Input_CanPaste(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste) return;
        // The text box refuses a paste that isn't text, before it gets to us.
        try { if (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList()) (e.CanExecute, e.Handled) = (true, true); }
        catch { /* the clipboard is busy */ }
    }

    static List<string> Dropped(DragEventArgs e) =>
        (e.Data.GetData(DataFormats.FileDrop) as string[] ?? []).Where(Photos.IsPicture).ToList();

    void Photos_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;   // text dragged into the box
        e.Effects = InputArea.IsVisible && Dropped(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Photos_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || !InputArea.IsVisible) return;
        e.Handled = true;
        AddPhotos(Dropped(e));
    }

    void Send_Click(object sender, RoutedEventArgs e) => Send();

    /// <summary>A question from elsewhere in ForgeControl (e.g. a test print to judge): <paramref name="shown"/> appears in
    /// the chat as yours; <paramref name="prompt"/> is what Claude gets (the details it needs). False if it couldn't be sent.</summary>
    public bool Ask(string shown, string prompt)
    {
        if (_session is { Busy: true }) { Info("Claude is still working: wait, or press Stop, then ask again."); return false; }
        if (!EnsureSession()) return false;
        try
        {
            _session!.Send(prompt);
            _items.Add(new UserItem(shown));
            return true;
        }
        catch (Exception e) { Info("Couldn't send: " + PlainError.Text(e), true); return false; }
    }

    void Input_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            Send();
        }
    }

    void Stop_Click(object sender, RoutedEventArgs e)
    {
        _session?.Interrupt();
        Info("Stopped.");
    }

    void NewChat_Click(object sender, RoutedEventArgs e)
    {
        if (!_trustAlways) TrustOff();   // 3-hour trust is for one conversation; "until I turn it off" stays
        _session?.Dispose();
        _session = null;
        _resume = false;
        App.Settings.ClaudeSessionId = null;
        App.Settings.Save();
        _items.Clear();
        _tools.Clear();
        _live = null;
        try { File.Delete(ChatPath); } catch { }
        SetStatus("Ready");
        FocusInput();
    }

    void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    public void Shutdown()
    {
        if (_items.Count > 0) { _saveTimer?.Stop(); SaveChat(); }
        _session?.Dispose();
    }
}
