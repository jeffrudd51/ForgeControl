using System.Diagnostics;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;

namespace ForgeControl.ViewModels;

public sealed class PrinterViewModel : ObservableObject, IAsyncDisposable
{
    readonly MoonrakerClient _mr;
    CameraFeed _cam;
    bool _mainVisible = true;
    int _popouts;
    readonly int _webPort;
    PrinterConfig _config;

    /// <summary>The printer as set up in Settings.</summary>
    public PrinterConfig Config => _config;

    /// <summary>What this printer offers, from its kind and its live object list.</summary>
    public PrinterFeatures Features { get => _features; private set { if (_features == value) return; _features = value; OnPropertyChanged(nameof(Features)); } }
    PrinterFeatures _features;
    /// <summary>A Kobra's ACE gates from Rinkhals' mmu object; null on a U1 (MultiACE's ace object is used instead).</summary>
    public MmuState? Mmu { get; private set; }
    /// <summary>A Kobra's machine preset name ("Anycubic Kobra S1 0.4 nozzle"), from its reported settings; null if unknown.</summary>
    public string? KobraMachine => IsKobra
        ? SlicerProfiles.KobraMachine(_mr.DeviceType, J.Str(Obj("virtual_sdcard")?["printer_settings_id"]), Tools.FirstOrDefault()?.Nozzle?.Size)
        : null;
    /// <summary>The model a Kobra reports ("Anycubic Kobra S1"), or null.</summary>
    public string? KobraModel => IsKobra
        ? SlicerProfiles.KobraModel(_mr.DeviceType, J.Str(Obj("virtual_sdcard")?["printer_settings_id"]))
        : null;
    public string Kind => _config.Kind;
    public string KindLabel => PrinterKind.Label(_config.Kind);
    public bool IsU1 => PrinterKind.IsU1(_config.Kind);
    public bool IsKobra => PrinterKind.IsKobra(_config.Kind);
    StagedJob? _job;           // the print being staged right now
    StagedJob? _pending;       // finished, waiting for Save / Don't save
    string _thumbFile = "";
    /// <summary>The file on the printer now (printing, or the last one), as Moonraker reports it.</summary>
    public string CurrentFile => _thumbFile;
    byte[]? _thumbBytes;
    double _slicerEstimate;

    // Event detection
    string? _lastState;
    string _lastFile = "";
    int _lastLayer;
    double _lastProgress;
    readonly HashSet<string> _seenExceptions = new();
    readonly Dictionary<int, bool> _aceConnected = new();
    DateTime _pauseRequested = DateTime.MinValue, _cancelRequested = DateTime.MinValue;
    CancellationTokenSource? _offlineTimer;
    bool _offlineAlerted;

    /// <summary>Something happened that's worth a notification.</summary>
    public event Action<PrinterAlert>? Alert;

    string _name;
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Host { get; }

    /// <summary>
    /// Renamed: same printer and connection, new name. The print being tracked and any waiting to be saved take the
    /// new name too (they're found by it).
    /// </summary>
    public void Rename(PrinterConfig c)
    {
        _config = c;
        ReloadPlug();
        if (c.Name == Name) return;
        Name = c.Name;
        foreach (var j in new[] { _job, _pending }.OfType<StagedJob>().Distinct())
        {
            j.Info.Printer = c.Name;
            j.Save();
        }
        Update();
    }
    public ObservableCollection<ToolViewModel> Tools { get; } = new();
    public ObservableCollection<AceUnitViewModel> AceUnits { get; } = new();
    /// <summary>ACE slots that don't feed a toolhead (only with more than one ACE).</summary>
    public ObservableCollection<AceSlotViewModel> ExtraSlots { get; } = new();
    bool _hasExtraSlots;
    public bool HasExtraSlots { get => _hasExtraSlots; private set => Set(ref _hasExtraSlots, value); }
    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand CancelCommand { get; }

    public PrinterViewModel(PrinterConfig config)
    {
        _name = config.Name;
        Host = config.Host;
        _webPort = config.WebPort;
        _config = config;
        _features = PrinterFeatures.From(config.Kind, null);
        MultiAce = new MultiAceApi(config.Host, config.WebPort);
        SaveCommand = new RelayCommand(RequestSave);
        DiscardCommand = new RelayCommand(DiscardPending);
        // A client keeps nothing itself: the server stages prints and its list drives the banner.
        PendingSave = App.Settings.IsClient ? null : Staging.Pending(Name).FirstOrDefault();
        _mr = new MoonrakerClient(config.Host, config.MoonrakerPort);
        _mr.StatusChanged += Update;
        _mr.LinkChanged += Update;
        _mr.GcodeResponse += OnRunoutMessage;
        _mr.GcodeResponse += line => { if (_eject.Line(line, DateTime.UtcNow)) UpdateEjectNote(); };

        // Shared with any other card (or pop-out) for the same printer: one connection per camera.
        _cam = CameraFeed.For(config.Host, config.WebPort, config.Name, CameraFeed.BuiltIn, config.Kind);
        _cam.FrameReady += OnFrame;
        _cam.LiveChanged += OnLive;

        // A Kobra is a one-head printer (until Job 17 reports its ACE gates); a U1 has T0–T3.
        for (var i = 0; i < (PrinterKind.IsKobra(config.Kind) ? 1 : 4); i++) Tools.Add(new ToolViewModel($"T{i}"));

        PauseCommand = new RelayCommand(() =>
        {
            _pauseRequested = DateTime.Now;
            Run("Pause", () => _mr.CallAsync("printer.print.pause"));
        }, () => !Busy);
        ResumeCommand = new RelayCommand(() => Run("Resume", () => _mr.CallAsync("printer.print.resume")), () => !Busy);
        CancelCommand = new RelayCommand(ConfirmCancel, () => !Busy);
        ReloadPlug();
        Update();
    }

    public void Start()
    {
        _mr.Start();
        UpdateCamera();
        if (HasPlug) _ = RefreshPlugAsync();
        // MultiACE doesn't always push its slot/filament changes, so re-read them now and then.
        _aceTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _aceTimer.Tick += async (_, _) =>
        {
            UpdateEjectNote();   // an eject that stopped without saying so
            if (Features.MultiAce) await RefreshAceAsync();
            if (IsU1 && ++_usbTicks % 12 == 1) await CheckUsbCameraAsync();   // about once a minute
            if (HasPlug) await RefreshPlugAsync();
        };
        _aceTimer.Start();
    }

    // ---- a USB camera plugged into the printer ----------------------------------------------------

    int _usbTicks;
    bool _hasUsbCamera;

    /// <summary>A USB camera is plugged into the printer and answering (checked about once a minute).</summary>
    public bool HasUsbCamera { get => _hasUsbCamera; private set { if (Set(ref _hasUsbCamera, value)) ApplyCameraChoice(); } }
    /// <summary>The camera showing now: "USB" or "Built-in".</summary>
    public string CameraSourceText => _cam.Path == CameraFeed.Usb ? "USB" : "Built-in";
    public string CameraSwitchTip => _cam.Path == CameraFeed.Usb ? "Showing the USB camera: click for the printer's own" : "Showing the printer's own camera: click for the USB camera";

    RelayCommand? _switchCamera;
    public RelayCommand SwitchCameraCommand => _switchCamera ??= new RelayCommand(() =>
    {
        _config.UsbCamera = _cam.Path != CameraFeed.Usb;
        App.Settings.Save();
        ApplyCameraChoice();
    });

    // ---- the other camera as a small picture ------------------------------------------------------

    CameraFeed? _small;
    readonly object _smallViewer = new();
    ImageSource? _smallFrame;

    /// <summary>Two cameras and the small picture is turned on.</summary>
    public bool SmallShown => HasUsbCamera && IsU1 && _config.SmallPicture;
    /// <summary>Turned on or off for this printer (it shows while a USB camera answers).</summary>
    public bool SmallPicture
    {
        get => _config.SmallPicture;
        set
        {
            if (_config.SmallPicture == value) return;
            _config.SmallPicture = value;
            App.Settings.Save();
            OnPropertyChanged(nameof(SmallPicture));
            UpdateSmall();
        }
    }
    /// <summary>The corner it sits in: 0 top left, 1 top right, 2 bottom left, 3 bottom right.</summary>
    public int SmallCorner
    {
        get => _config.SmallCorner is >= 0 and <= 3 ? _config.SmallCorner : 2;
        set
        {
            if (_config.SmallCorner == value) return;
            _config.SmallCorner = value;
            App.Settings.Save();
            OnPropertyChanged(nameof(SmallCorner));
        }
    }
    public ImageSource? SmallFrame { get => _smallFrame; private set => Set(ref _smallFrame, value); }

    void OnSmallFrame(System.Windows.Media.Imaging.BitmapSource f) => SmallFrame = f;

    /// <summary>Plays the other camera only while its small picture shows, so a second video costs nothing until it's wanted.</summary>
    void UpdateSmall()
    {
        var want = SmallShown && _watching ? CameraFeed.For(Host, _webPort, Name, _cam.Path == CameraFeed.Usb ? CameraFeed.BuiltIn : CameraFeed.Usb, _config.Kind) : null;
        if (!ReferenceEquals(want, _small))
        {
            if (_small != null) { _small.FrameReady -= OnSmallFrame; _small.RemoveViewer(_smallViewer); }
            _small = want;
            SmallFrame = want?.LastFrame;
            if (want != null) { want.FrameReady += OnSmallFrame; want.AddViewer(_smallViewer, 640); }
        }
        OnPropertyChanged(nameof(SmallShown));
    }

    /// <summary>The camera picked in the switch: the printer's own, or the USB one.</summary>
    public bool ShowsBuiltIn { get => _cam.Path != CameraFeed.Usb; set { if (value && !ShowsBuiltIn) SwitchCameraCommand.Execute(null); } }
    public bool ShowsUsb { get => _cam.Path == CameraFeed.Usb; set { if (value && !ShowsUsb) SwitchCameraCommand.Execute(null); } }

    async Task CheckUsbCameraAsync()
    {
        if (!IsOnline || !IsU1) { HasUsbCamera = false; return; }
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var r = await MoonrakerClient.Http.GetAsync(WebUrl(CameraFeed.Usb + "/snapshot.jpg"), System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var has = r.IsSuccessStatusCode && r.Content.Headers.ContentType?.MediaType?.StartsWith("image/") == true;
            if (has != HasUsbCamera) Log.Info($"{Name}: USB camera {(has ? "found" : "gone")}");
            HasUsbCamera = has;
        }
        catch { HasUsbCamera = false; }
    }

    /// <summary>Shows the USB camera when it's picked and answering, else the printer's own.</summary>
    void ApplyCameraChoice()
    {
        var want = IsU1 && _config.UsbCamera && HasUsbCamera ? CameraFeed.Usb : CameraFeed.BuiltIn;
        if (_cam.Path == want) { UpdateSmall(); return; }
        _cam.RemoveViewer(this);
        _cam.FrameReady -= OnFrame;
        _cam.LiveChanged -= OnLive;
        _cam = CameraFeed.For(Host, _webPort, Name, want, _config.Kind);
        _cam.FrameReady += OnFrame;
        _cam.LiveChanged += OnLive;
        CameraFrame = null;
        CameraLive = false;
        UpdateCamera();
        OnPropertyChanged(nameof(CameraSourceText));
        OnPropertyChanged(nameof(CameraSwitchTip));
        OnPropertyChanged(nameof(ShowsBuiltIn));
        OnPropertyChanged(nameof(ShowsUsb));
    }

    System.Windows.Threading.DispatcherTimer? _aceTimer;

    /// <summary>Re-reads MultiACE's live object straight from the printer (spools, head_source, dryer).</summary>
    public async Task RefreshAceAsync()
    {
        if (!Features.MultiAce) return;
        try { await _mr.ReloadAsync("ace"); } catch { /* offline: the next tick tries again */ }
    }

    // ---- camera -------------------------------------------------------------------------

    ImageSource? _frame;
    bool _cameraLive;
    public ImageSource? CameraFrame { get => _frame; private set => Set(ref _frame, value); }
    public bool CameraLive { get => _cameraLive; private set => Set(ref _cameraLive, value); }

    public void SetMainVisible(bool visible) { _mainVisible = visible; UpdateCamera(); }
    public void PopoutOpened() { _popouts++; UpdateCamera(); }
    public void PopoutClosed() { _popouts = Math.Max(0, _popouts - 1); UpdateCamera(); }

    bool _watching;

    int _shownFrames;
    long _fpsWindow = Environment.TickCount64;
    string _fpsText = "";
    /// <summary>"11 fps": frames actually drawn per second.</summary>
    public string CameraFpsText { get => _fpsText; private set { if (Set(ref _fpsText, value)) OnPropertyChanged(nameof(NameTip)); } }
    /// <summary>The address and how fast the camera draws, for a look at the name.</summary>
    public string NameTip => _fpsText.Length > 0 ? $"{Host}\nCamera: {_fpsText}" : Host;
    string _camDetail = "";
    /// <summary>The LIVE badge's tooltip: stream type, packets resent, frames skipped, play-out delay.</summary>
    public string CameraDetail { get => _camDetail; private set => Set(ref _camDetail, value); }

    void OnFrame(System.Windows.Media.Imaging.BitmapSource f)
    {
        if (!_watching) return;
        CameraFrame = f;
        _shownFrames++;
        var now = Environment.TickCount64;
        if (now - _fpsWindow >= 2000)
        {
            var shown = _shownFrames * 1000.0 / (now - _fpsWindow);
            CameraFpsText = $"{shown:0} fps";
            CameraDetail = _cam.Detail;
            if (_cam.Fps > shown + 2) Debug.WriteLine($"[{Name}] camera: received {_cam.Fps:0.0} fps, drawn {shown:0.0} fps");
            _shownFrames = 0;
            _fpsWindow = now;
        }
    }
    void OnLive(bool live) { if (_watching) CameraLive = live; }

    void UpdateCamera()
    {
        _watching = _mainVisible || _popouts > 0;
        if (_watching)
        {
            _cam.AddViewer(this, _popouts > 0 ? 1920 : 1280);
            // Joining a stream that's already running: show its picture straight away.
            CameraLive = _cam.IsLive;
            if (_cam.LastFrame != null) CameraFrame = _cam.LastFrame;
        }
        else
        {
            _cam.RemoveViewer(this);
            CameraLive = false;
        }
        UpdateSmall();
    }

    // ---- status -------------------------------------------------------------------------

    string _status = "Connecting…", _jobTitle = "", _jobSubtitle = "", _timeLeft = "", _eta = "",
           _bed = "", _chamber = "", _error = "";
    Brush _statusBrush = Colors2.Gray;
    double _progress;
    bool _hasJob, _canPause, _canResume, _canCancel, _busy, _online, _hasSkipParts;
    ImageSource? _thumb;

    public string StatusText { get => _status; private set => Set(ref _status, value); }
    public Brush StatusBrush { get => _statusBrush; private set => Set(ref _statusBrush, value); }
    string _statusKind = "";
    /// <summary>"warn" or "bad" when the state needs you, else empty: a printer that is fine stays quiet.</summary>
    public string StatusKind { get => _statusKind; private set => Set(ref _statusKind, value); }
    string _headline = "";
    /// <summary>The one thing to know, in big letters: when it's done, or what it waits for.</summary>
    public string Headline { get => _headline; private set => Set(ref _headline, value); }

    bool _isReady;
    /// <summary>Idle with nothing waiting: the headline doesn't need big letters.</summary>
    public bool IsReady { get => _isReady; private set => Set(ref _isReady, value); }

    void SayHeadline()
    {
        IsReady = IsOnline && !HasJob && !HasNextUp && JobState is not ("paused" or "error");
        Headline = !IsOnline ? "" : JobState == "paused" ? "Paused" : HasJob ? (EtaText.Length > 0 ? EtaText : "Working out the time")
                 : HasNextUp ? (StartNextCommand == null ? "" : NextUpText.StartsWith("Starts ") ? "Keep the bed clear" : "Clear the bed")
                 : JobState == "error" ? "Stopped with an error" : "Ready for the next print";
        // The headline says it already.
        CanStartNext = HasNextUp && StartNextCommand != null;
        JobLine = HasJob || HasNextUp ? "" : JobSubtitle;
    }
    bool _canStartNext;
    public bool CanStartNext { get => _canStartNext; private set => Set(ref _canStartNext, value); }
    string _jobLine = "";
    /// <summary>The small line of an idle printer: how the last print ended.</summary>
    public string JobLine { get => _jobLine; private set => Set(ref _jobLine, value); }

    /// <summary>The look was switched: colors picked in code are picked again.</summary>
    internal void LookChanged() => Update();
    public bool IsOnline { get => _online; private set { Set(ref _online, value); OnPropertyChanged(nameof(CameraWaitText)); } }
    /// <summary>What the camera's place says while there is no picture.</summary>
    public string CameraWaitText => IsOnline ? "Camera connecting…" : "The printer is offline. ForgeControl keeps trying.";
    public string JobTitle { get => _jobTitle; private set => Set(ref _jobTitle, value); }
    public string JobSubtitle { get => _jobSubtitle; private set => Set(ref _jobSubtitle, value); }
    public string TimeLeftText { get => _timeLeft; private set => Set(ref _timeLeft, value); }
    /// <summary>When the running print is expected to end.</summary>
    public DateTime? EndsAt { get; private set; }
    public string EtaText { get => _eta; private set => Set(ref _eta, value); }
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public bool HasJob { get => _hasJob; private set => Set(ref _hasJob, value); }
    public ImageSource? Thumbnail { get => _thumb; private set => Set(ref _thumb, value); }
    public string BedText { get => _bed; private set => Set(ref _bed, value); }
    public string ChamberText { get => _chamber; private set => Set(ref _chamber, value); }
    public bool CanPause { get => _canPause; private set => Set(ref _canPause, value); }
    public bool CanResume { get => _canResume; private set => Set(ref _canResume, value); }
    public bool CanCancel { get => _canCancel; private set => Set(ref _canCancel, value); }
    /// <summary>While printing or paused with two or more labelled parts: the card shows Skip a part…</summary>
    public bool HasSkipParts { get => _hasSkipParts; private set => Set(ref _hasSkipParts, value); }
    /// <summary>The running print's parts from Klipper's exclude_object (empty for a file without labels).</summary>
    public IReadOnlyList<SkipParts.Part> SkipList => SkipParts.Read(Obj("exclude_object"));
    /// <summary>The plate, for the skip map.</summary>
    public (double MinX, double MinY, double MaxX, double MaxY) SkipBed => SkipParts.Bed;
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public string ErrorText { get => _error; private set => Set(ref _error, value); }
    /// <summary>One plain sentence for an action this printer doesn't have (e.g. a U1 macro on a Kobra).</summary>
    public void SayNotOffered() => ErrorText = "This printer doesn't offer that.";

    /// <summary>Raw state of the current job ("printing", "paused", …) for the window summary.</summary>
    public string JobState { get; private set; } = "";
    public event Action? Changed;

    internal JsonObject? Obj(string name) => _mr.State.TryGetValue(name, out var o) ? o : null;

    /// <summary>A Klipper object as last reported (e.g. "heater_bed", "extruder1"), or null. UI thread only.</summary>
    public JsonObject? Status(string name) => Obj(name);

    /// <summary>The printer's Moonraker link, for the printer window (files, history, heaters).</summary>
    public MoonrakerClient Moonraker => _mr;

    void Update()
    {
        var ps = Obj("print_stats");
        var state = J.Str(ps?["state"]) ?? "";
        var online = _mr.Link == LinkState.Online;
        IsOnline = online;
        if (online && _mr.KnownObjects is { Count: > 0 } known)
            Features = PrinterFeatures.From(_config.Kind, known);
        JobState = online ? state : "";

        (StatusText, StatusBrush) = _mr.Link switch
        {
            LinkState.Connecting => ("Connecting…", Colors2.Gray),
            LinkState.Offline => ("Offline", Colors2.Red),
            LinkState.KlipperNotReady => ($"Klipper {(_mr.KlippyState is { Length: > 0 } k ? k : "not ready")}", Colors2.Amber),
            _ => state switch
            {
                "printing" => ("Printing", Colors2.Green),
                "paused" => ("Paused", Colors2.Amber),
                "error" => ("Error", Colors2.Red),
                // Finished, cancelled or nothing printed yet: free for the next print. The card's "Last: …" line says how the last one ended.
                _ => ("Ready", Colors2.Blue),
            },
        };

        // Job
        var file = J.Str(ps?["filename"]) ?? "";
        var jobName = NameCleaner.JobName(file);
        var active = online && state is "printing" or "paused";
        HasJob = active;
        if (!active) _lookState = state;   // so the next print starts its finish pictures afresh

        if (online && file.Length > 0 && file != _thumbFile)
        {
            _thumbFile = file;
            Thumbnail = null;
            _thumbBytes = null;
            _slicerEstimate = 0;
            _ = LoadFileInfoAsync(file);
        }
        else if (file.Length == 0) { _thumbFile = ""; Thumbnail = null; _thumbBytes = null; }

        if (active)
        {
            var progress = J.Num(Obj("display_status")?["progress"]) is double dp and > 0
                ? dp : J.Num(Obj("virtual_sdcard")?["progress"]) ?? 0;
            Progress = progress;
            var info = ps?["info"] as JsonObject;
            var layer = J.Num(info?["current_layer"]);
            var layers = J.Num(info?["total_layer"]);
            JobTitle = jobName;
            JobSubtitle = $"{progress:P0}" + (layers is > 0 ? $", layer {layer ?? 0:0} of {layers:0}" : "");
            WatchForFinish(state, layer, layers, progress);

            var dur = J.Num(ps?["print_duration"]) ?? 0;
            double? left = progress > 0.05 ? dur / progress - dur
                         : _slicerEstimate > 0 ? Math.Max(0, _slicerEstimate - dur) : (double?)null;
            TimeLeftText = left is { } l ? $"{Fmt.Duration(l)} left" : "Estimating…";
            EndsAt = left is { } l1 ? DateTime.Now.AddSeconds(l1) : null;
            EtaText = left is { } l2 && state == "printing" ? $"Done {DateTime.Now.AddSeconds(l2):h:mm tt}" : "";
        }
        else
        {
            Progress = 0;
            TimeLeftText = EtaText = "";
            EndsAt = null;
            JobTitle = !online ? "" : state == "error" ? "Stopped with an error" : "Ready for the next print";
            JobSubtitle = online && jobName.Length > 0 && state is "complete" or "cancelled" or "error"
                ? $"Last: {jobName} ({(state == "complete" ? "finished" : state == "cancelled" ? "cancelled" : "failed")})" : "";
            var msg = J.Str(ps?["message"]);
            if (online && state == "error" && msg is { Length: > 0 }) JobSubtitle = msg;
        }

        StatusKind = _mr.Link switch { LinkState.Offline => "bad", LinkState.KlipperNotReady => "warn",
                                       LinkState.Online when state == "error" => "bad", LinkState.Online when state == "paused" => "warn", _ => "" };
        SayHeadline();

        // Temperatures
        var bed = Obj("heater_bed");
        var bedTarget = J.Num(bed?["target"]) ?? 0;
        BedText = $"Bed {Fmt.Temp(J.Num(bed?["temperature"]))}" + (bedTarget > 0 ? $" → {bedTarget:0}°" : "");
        var cav = J.Num(Obj("temperature_sensor cavity")?["temperature"]);
        ChamberText = cav is { } c ? $"Chamber {c:0}°" : "";

        var activeExtruder = J.Str(Obj("toolhead")?["extruder"]) ?? "";
        var taskConfig = Obj("print_task_config");
        for (var i = 0; i < Tools.Count; i++)
        {
            var name = i == 0 ? "extruder" : $"extruder{i}";
            Tools[i].Update(Obj(name), online && activeExtruder == name, taskConfig, i, !IsKobra);
            Tools[i].IsPrinting = online && state == "printing" && activeExtruder == name;
        }

        // ACE units: MultiACE's ace object on a U1, or Rinkhals' Happy Hare mmu object on a Kobra.
        var ace = Features.MultiAce ? Obj("ace") : null;
        if (Features.MultiAce)
        {
            Mmu = null;
            var aces = ace?["aces"] as JsonArray;
            var n = aces?.Count ?? 0;
            while (AceUnits.Count < n) AceUnits.Add(new AceUnitViewModel(this, AceUnits.Count));
            while (AceUnits.Count > n) AceUnits.RemoveAt(AceUnits.Count - 1);
            for (var u = 0; u < n; u++)
                if (aces![u] is JsonObject unit)
                {
                    var ui = u;
                    AceUnits[u].Update(unit, u, n, ace!["head_source"] as JsonObject, slot => SpoolAt($"{ui}_{slot}"));
                }

            // One tile per toolhead, showing the ACE slot that feeds it. Slots feeding no head (a second ACE)
            // are listed separately.
            var attached = new HashSet<AceSlotViewModel>();
            var headSource = ace?["head_source"] as JsonObject;
            var multi = J.Str(ace?["mode"]) == "multi";
            for (var i = 0; i < Tools.Count; i++)
            {
                int a = 0, s = i;
                var failed = false;
                if (headSource?[i.ToString()] is JsonObject src)
                {
                    a = (int)(J.Num(src["ace_index"]) ?? 0);
                    s = (int)(J.Num(src["slot"]) ?? i);
                    failed = J.Bool(src["load_failed"]);
                }
                else if (!multi) { Tools[i].AttachSlot(null, n > 1); continue; }
                var slot = a < AceUnits.Count && s < AceUnits[a].Slots.Count ? AceUnits[a].Slots[s] : null;
                Tools[i].AttachSlot(slot, n > 1, failed);
                if (slot != null) attached.Add(slot);
            }
            var extra = AceUnits.SelectMany(u => u.Slots).Where(sl => !attached.Contains(sl)).ToList();
            if (!extra.SequenceEqual(ExtraSlots))
            {
                ExtraSlots.Clear();
                foreach (var sl in extra) ExtraSlots.Add(sl);
            }
            HasExtraSlots = ExtraSlots.Count > 0;
        }
        else if (IsKobra && Features.Ace && Obj("mmu") is JsonObject mmuObj && MmuState.Read(mmuObj) is { } mmu)
        {
            Mmu = mmu;
            var units = mmu.Units;
            while (AceUnits.Count < units) AceUnits.Add(new AceUnitViewModel(this, AceUnits.Count));
            while (AceUnits.Count > units) AceUnits.RemoveAt(AceUnits.Count - 1);
            for (var u = 0; u < units; u++) AceUnits[u].UpdateMmu(mmu, u, units);

            // The tools that point at a gate (ttg_map) show its slot; the rest are listed separately, read-only.
            var attached = new HashSet<AceSlotViewModel>();
            for (var i = 0; i < Tools.Count; i++)
            {
                AceSlotViewModel? slot = null;
                if (mmu.GateForTool(i) is int g)
                {
                    var unit = g / 4;
                    var index = g % 4;
                    if (unit < AceUnits.Count && index < AceUnits[unit].Slots.Count) slot = AceUnits[unit].Slots[index];
                }
                Tools[i].AttachSlot(slot, units > 1);
                if (slot != null) attached.Add(slot);
            }
            var extra = AceUnits.SelectMany(u => u.Slots).Where(sl => !attached.Contains(sl)).ToList();
            if (!extra.SequenceEqual(ExtraSlots))
            {
                ExtraSlots.Clear();
                foreach (var sl in extra) ExtraSlots.Add(sl);
            }
            HasExtraSlots = ExtraSlots.Count > 0;
        }
        else
        {
            Mmu = null;
            while (AceUnits.Count > 0) AceUnits.RemoveAt(AceUnits.Count - 1);
            for (var i = 0; i < Tools.Count; i++) Tools[i].AttachSlot(null, false);
            if (ExtraSlots.Count > 0) ExtraSlots.Clear();
            HasExtraSlots = false;
        }

        // Chamber light: on when any channel is lit.
        var led = (Obj("led cavity_led")?["color_data"] as JsonArray)?.FirstOrDefault() as JsonArray;
        HasLight = online && led != null;
        LightOn = led != null && led.Any(c => (J.Num(c) ?? 0) > 0);

        CanPause = online && state == "printing";
        CanResume = online && state == "paused";
        CanCancel = online && state is "printing" or "paused";
        HasSkipParts = online && IsU1 && Features.ExcludeObject && state is "printing" or "paused"
                       && SkipParts.Read(Obj("exclude_object")).Count >= 2;

        CaptureMesh(state);
        // After a firmware update: each time the link comes back, ask whether the printer really restarted.
        if (online && _aceRestarting && _mr.LinkSince > _aceRestartAsked && _mr.LinkSince != _aceLinkSeen)
        { _aceLinkSeen = _mr.LinkSince; _ = CheckAceRestartedAsync(); }
        if (online && Features.MultiAce && DateTime.Now - _aceChecked > TimeSpan.FromHours(12)) CheckAceUpdate();
        DetectEvents(online, state, file, jobName);
        Changed?.Invoke();
    }

    // ---- MultiACE updates ----------------------------------------------------------------------
    // The update goes the way it's done by hand: a firmware image's link put into the printer's Firmware Config page,
    // which downloads, installs and restarts. The images (paxx Extended Firmware with MultiACE built in) are listed newest
    // first on MultiACE's download page, so the button takes the newest from there. MultiACE's own check (it asks GitHub)
    // only counts when the page can't be read. MultiACE's own install (with "persistent updates") is not used.

    DateTime _aceChecked = DateTime.MinValue;
    string? _aceLatest, _aceCurrent, _aceUpdateNote;
    FirmwareImages.Image? _aceImage;
    bool _aceUpdating, _aceRestarting, _aceStarting;
    /// <summary>When the firmware said it was installed (the printer restarts); the link seen since (checked once each).</summary>
    DateTime _aceRestartAsked, _aceLinkSeen;

    /// <summary>A newer MultiACE is out for this printer (checked about every 12 hours), or a note about the update.</summary>
    public bool HasAceUpdate => _aceLatest != null || _aceUpdateNote != null || _aceUpdating;
    public string AceUpdateText => _aceUpdating ? "Updating firmware…" : _aceUpdateNote ?? $"MultiACE {_aceLatest} available";
    public string AceUpdateTip => _aceUpdating
        ? $"{Name} is downloading and installing the firmware. It restarts by itself when it's done."
        : _aceUpdateNote ?? $"MultiACE {_aceCurrent} is installed; {_aceLatest} is out" +
          (_aceImage != null ? $" ({_aceImage.File})" : "") + ". Click to install it (only while the printer is idle).";

    RelayCommand? _aceUpdateCommand;
    public RelayCommand AceUpdateCommand => _aceUpdateCommand ??= new RelayCommand(UpdateMultiAce);

    /// <summary>
    /// What to offer: the newest image on the download page when its MultiACE is newer than the installed one; else
    /// MultiACE's own "update available" (no image then, so the link is pasted by hand); else nothing.
    /// </summary>
    public static (string? Latest, FirmwareImages.Image? Image) AceOffer(string? current, string? aceLatest, bool aceAvailable,
                                                                        IReadOnlyList<FirmwareImages.Image> images)
    {
        if (FirmwareImages.Newest(images) is { } newest && FirmwareImages.IsNewer(FirmwareImages.AceVersion(newest), current))
            return (FirmwareImages.AceVersion(newest), newest);
        return aceAvailable && images.Count == 0 ? (aceLatest, null) : (null, null);
    }

    /// <summary>Asks the printer which MultiACE it has, and the download page what's newest. Returns whether one is out.</summary>
    async Task<bool> RefreshAceOfferAsync(TimeSpan pageAge)
    {
        var (cur, lat, available, _) = await MultiAce.UpdateCheckAsync();
        var images = await FirmwareImages.ListAsync(pageAge);
        _aceCurrent = cur;
        (_aceLatest, _aceImage) = AceOffer(cur, lat, available, images);
        _aceChecked = DateTime.Now;
        return _aceLatest != null;
    }

    /// <summary>Checks for a newer MultiACE: shortly after the printer connects, then every 12 hours.</summary>
    async void CheckAceUpdate()
    {
        if (!Features.MultiAce || !IsOnline || Ace == null || _aceUpdating || DateTime.Now - _aceChecked < TimeSpan.FromHours(12)) return;
        _aceChecked = DateTime.Now;
        try
        {
            if (await RefreshAceOfferAsync(TimeSpan.FromMinutes(30)))
            {
                if (!_aceRestarting) _aceUpdateNote = null;
                Log.Info($"{Name}: MultiACE {_aceLatest} is out ({_aceCurrent} installed)" + (_aceImage != null ? $": {_aceImage.File}" : ""));
            }
        }
        catch (Exception e) { Log.Warn($"{Name}: couldn't check for a MultiACE update", e); }
        NotifyAceUpdate();
    }

    void NotifyAceUpdate()
    {
        OnPropertyChanged(nameof(HasAceUpdate));
        OnPropertyChanged(nameof(AceUpdateText));
        OnPropertyChanged(nameof(AceUpdateTip));
    }

    async void UpdateMultiAce()
    {
        if (!Features.MultiAce) { ErrorText = "This printer doesn't offer that."; return; }
        if (_aceUpdating) return;
        if (_aceUpdateNote != null && !_aceRestarting) { _aceUpdateNote = null; NotifyAceUpdate(); if (_aceLatest == null) return; }
        if (_aceRestarting) { _ = CheckAceRestartedAsync(); return; }
        if (PrintState is "printing" or "paused" || AceMoving)
        { ErrorText = $"The firmware can be updated when {Name} is idle."; return; }

        // Look again now, so the link is the newest one even if a release came out since the last check.
        try { await RefreshAceOfferAsync(TimeSpan.FromMinutes(1)); NotifyAceUpdate(); }
        catch (Exception e) { Log.Warn($"{Name}: couldn't check for a MultiACE update", e); }
        var image = _aceImage;
        var url = Views.Prompt.Ask(Application.Current.MainWindow, $"Update {Name}'s firmware",
            (_aceLatest != null ? $"MultiACE {_aceLatest} is out ({_aceCurrent} installed). " : "") +
            (image != null
                ? $"Newest firmware: {image.File}, from MultiACE's download page. {Name} downloads it from this link, installs it " +
                  "and restarts by itself (a few minutes)."
                : $"Paste the firmware link, the one you'd put in {Name}'s Firmware Config page. The printer downloads it, " +
                  "installs it and restarts by itself."),
            image?.Url ?? App.Settings.FirmwareLink ?? "", okText: "Install");
        if (url == null) return;
        url = url.Trim();
        if (!FirmwareConfigApi.IsLink(url)) { ErrorText = "That isn't a web link (it should start with http:// or https://)."; return; }
        if (PrintState is "printing" or "paused" || AceMoving)
        { ErrorText = $"The firmware can be updated when {Name} is idle."; return; }
        if (App.Settings.FirmwareLink != url) { App.Settings.FirmwareLink = url; App.Settings.Save(); }
        await InstallFirmwareAsync(url);
    }

    /// <summary>
    /// From the phone page: installs the newest firmware image on the download page (the phone has no box to paste a
    /// link in). Returns at once with null when the install has started (it runs for minutes; the card follows it), or
    /// the reason it can't.
    /// </summary>
    public async Task<string?> StartAceUpdateAsync()
    {
        if (!Features.MultiAce) return "This printer doesn't offer that.";
        if (_aceUpdating) return $"{Name} is already updating.";
        if (_aceRestarting) return $"{Name} is restarting after an update.";
        if (!IsOnline) return $"{Name} is offline.";
        if (PrintState is "printing" or "paused" || AceMoving) return $"The firmware can be updated when {Name} is idle.";
        if (_aceStarting) return $"{Name} is already starting an update.";
        _aceStarting = true;     // a second tap while the page is read again
        try { await RefreshAceOfferAsync(TimeSpan.FromMinutes(1)); NotifyAceUpdate(); }
        catch (Exception e) { Log.Warn($"{Name}: couldn't check for a MultiACE update", e); }
        finally { _aceStarting = false; }
        if (_aceUpdating) return $"{Name} is already updating.";
        if (_aceImage is not { } image)
            return _aceLatest != null
                ? "MultiACE's download page couldn't be read. Paste the firmware link on the PC instead."
                : $"{Name} already has the newest MultiACE.";
        if (PrintState is "printing" or "paused" || AceMoving) return $"The firmware can be updated when {Name} is idle.";
        _ = InstallFirmwareAsync(image.Url);
        return null;
    }

    /// <summary>The newest firmware image's file name while one is offered (for the phone's confirm question).</summary>
    public string? AceOfferFile => _aceLatest != null ? _aceImage?.File : null;
    public bool AceUpdating => _aceUpdating;

    /// <summary>Has the printer download and install the firmware at <paramref name="url"/>, then waits for its restart.</summary>
    async Task InstallFirmwareAsync(string url)
    {
        _aceUpdating = true;
        _aceUpdateNote = null;
        NotifyAceUpdate();
        Log.Info($"{Name}: firmware update from {url}");
        try
        {
            var fw = new FirmwareConfigApi(Config.Host, Config.WebPort);
            var (outcome, lines) = await Task.Run(() => fw.UpgradeAsync(url, null, TimeSpan.FromMinutes(20)));
            var last = lines.LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "no answer";
            if (outcome == FirmwareConfigApi.Outcome.Failed)
            {
                Log.Warn($"{Name}: firmware update failed. The printer said:\n" + string.Join("\n", lines.TakeLast(20)));
                _aceUpdateNote = $"Firmware update failed: {last}";
            }
            else
            {
                // Installed, or the answer was cut off (it restarts the moment it's done): either way, wait for it to
                // come back and ask MultiACE what it has now.
                Log.Info($"{Name}: firmware update {(outcome == FirmwareConfigApi.Outcome.Installed ? "installed" : "ended without a result")} ({last})");
                _aceLatest = null;
                _aceRestartAsked = DateTime.Now;
                _aceRestarting = true;
                _aceUpdateNote = outcome == FirmwareConfigApi.Outcome.Installed
                    ? $"Firmware installed. {Name} is restarting"
                    : $"{Name} stopped answering during the update; it may be restarting";
            }
        }
        catch (Exception e)
        {
            Log.Warn($"{Name}: firmware update failed", e);
            _aceUpdateNote = $"Firmware update failed: {PlainError.Text(e)}";
        }
        finally { _aceUpdating = false; NotifyAceUpdate(); }
    }

    /// <summary>
    /// Whether the printer restarted since the firmware was installed (its uptime is shorter than the wait). If so, the
    /// wait ends and MultiACE is asked again, so the card says which version it has now.
    /// </summary>
    async Task<bool> CheckAceRestartedAsync()
    {
        if (!_aceRestarting || !IsOnline) return false;
        double? up = null;
        try { up = J.Num((await _mr.CallAsync("machine.proc_stats"))?["system_uptime"]); }
        catch (Exception e) { Log.Warn($"{Name}: couldn't read the printer's uptime", e); }
        if (!RestartedSince(up, DateTime.Now, _aceRestartAsked)) return false;
        _aceRestarting = false;
        _aceChecked = DateTime.MinValue;
        try
        {
            var more = await RefreshAceOfferAsync(TimeSpan.FromMinutes(30));
            _aceUpdateNote = $"{Name} is back with MultiACE {_aceCurrent}";
            Log.Info($"{Name}: back after the firmware update, MultiACE {_aceCurrent}" + (more ? $" ({_aceLatest} is out)" : ""));
        }
        catch (Exception e)
        {
            Log.Warn($"{Name}: back after the firmware update, but MultiACE didn't answer", e);
            _aceUpdateNote = $"{Name} is back, but MultiACE didn't answer yet";
        }
        NotifyAceUpdate();
        return true;
    }


    /// <summary>The printer's uptime (seconds) says it started after <paramref name="asked"/>.</summary>
    public static bool RestartedSince(double? uptimeSeconds, DateTime now, DateTime asked) =>
        uptimeSeconds is { } up && now - TimeSpan.FromSeconds(up) > asked;

    // ---- runout backup ------------------------------------------------------------------------

    /// <summary>
    /// What takes over if this head's spool runs out mid-print, as the firmware would do it: another head loaded with the
    /// same filament and colour (the printer's own auto-replenish), else a backup ACE slot with the same type and colour
    /// (MultiACE's Quad Replenish: in multi mode the same slot on another ACE, in head mode the head's ACE's other slots).
    /// Null when nothing would.
    /// </summary>
    public string? RunoutBackup(int head)
    {
        var me = FilamentCheck.LoadedFor(this, head);
        if (me.Empty) return null;
        var task = Obj("print_task_config");
        var ignoreColor = J.Bool(task?["replenish_ignore_color"]);
        string Mat(string t) => Services.ProjectConverter.MaterialOf(t);
        bool Same(string type, Brush? color) =>
            Mat(type) == Mat(me.Type) && (ignoreColor || string.Equals(color?.ToString(), me.Color?.ToString(), StringComparison.OrdinalIgnoreCase));

        if (J.Bool(task?["auto_replenish_filament"]))
            for (var h = 0; h < Tools.Count; h++)
                if (h != head && FilamentCheck.LoadedFor(this, h) is { Empty: false } o && Same(o.Type, o.Color))
                    return $"T{h}";

        if (J.Bool(Ace?["quad_replenish"]) && me.Ace >= 0)
        {
            var multi = J.Str(Ace?["mode"]) == "multi";
            foreach (var u in AceUnits)
                foreach (var s in u.Slots)
                {
                    var candidate = multi ? u.Index != me.Ace && s.SlotIndex == me.Slot : u.Index == me.Ace && s.SlotIndex != me.Slot;
                    if (candidate && !s.IsEmpty && !s.Unknown && Same(s.Material.Split(' ')[0], s.ColorBrush))
                        return AceUnits.Count > 1 ? $"ACE {u.Index + 1} slot {s.SlotIndex + 1}" : $"slot {s.SlotIndex + 1}";
                }
        }
        return null;
    }

    /// <summary>A toolhead ran out of filament during a print (0-based head).</summary>
    public event Action<PrinterViewModel, int>? RanOut;

    /// <summary>MultiACE's runout messages ("Head 4" is T3): a notification for each, so a backup taking over (or not) isn't missed.</summary>
    void OnRunoutMessage(string line)
    {
        static int T(Match m) => int.Parse(m.Groups[1].Value) - 1;
        Match m;
        // Tell the spool list first, while the printer still reports which slot fed the head.
        if ((m = Regex.Match(line, @"Quad Replenish: Head (\d+) ran out|\[multiACE\] Runout on Head (\d+)")).Success)
            RanOut?.Invoke(this, int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) - 1);

        if ((m = Regex.Match(line, @"Quad Replenish: Head (\d+) ran out - reloading from MMU (\d+) / Slot (\d+)")).Success)
            Raise(AlertKind.Problem, $"T{T(m)} ran out on {Name}",
                  $"Continuing from {(AceUnits.Count > 1 ? $"ACE {m.Groups[2].Value} " : "")}slot {m.Groups[3].Value} (the same filament). The print carries on by itself.");
        else if ((m = Regex.Match(line, @"Quad Replenish FAILED on Head (\d+)")).Success)
            Raise(AlertKind.Problem, $"T{T(m)} ran out on {Name}, and the backup didn't load",
                  "The print is paused. Check the backup spool, reload it, then resume.");
        else if ((m = Regex.Match(line, @"Head (\d+): runout again after only")).Success)
            Raise(AlertKind.Problem, $"T{T(m)} keeps running out on {Name}",
                  "Automatic reloading stopped for that head: this looks like a filament path problem. Check it, reload, then resume.");
        else if ((m = Regex.Match(line, @"\[multiACE\] Runout on Head (\d+)")).Success)
            Raise(AlertKind.Problem, $"T{T(m)} ran out on {Name}", "No backup took over, so the print is paused. Load filament, then resume.");
    }

    // ---- the bed mesh the printer measured ---------------------------------------------------

    /// <summary>The bed mesh from the last print, taken while it printed (the printer drops it afterwards).</summary>
    public sealed record MeasuredMesh(DateTime At, List<List<double>> Rows, double[] Min, double[] Max);
    public MeasuredMesh? LastMesh { get; private set; }
    string _meshKey = "";

    void CaptureMesh(string state)
    {
        if (state is not ("printing" or "paused") || Obj("bed_mesh") is not { } m || m["probed_matrix"] is not JsonArray pm || pm.Count < 2) return;
        var key = pm.ToJsonString();
        if (key == _meshKey) return;
        var rows = pm.OfType<JsonArray>().Select(r => r.Select(v => J.Num(v) ?? 0).ToList()).ToList();
        if (rows.Count < 2 || rows[0].Count < 2) return;
        _meshKey = key;
        static double[] Pair(JsonNode? n) => n is JsonArray a ? a.Select(v => J.Num(v) ?? 0).ToArray() : Array.Empty<double>();
        LastMesh = new MeasuredMesh(DateTime.Now, rows, Pair(m["mesh_min"]), Pair(m["mesh_max"]));
    }

    // ---- Gallery: staging each print, offering to save it --------------------------------

    public RelayCommand SaveCommand { get; }
    public RelayCommand DiscardCommand { get; }

    /// <summary>Raised when you choose Save to Gallery (card or notification); the app opens the save window.</summary>
    public event Action<PrinterViewModel, StagedJob>? SaveRequested;

    string _pendingText = "";
    public string PendingText { get => _pendingText; private set => Set(ref _pendingText, value); }
    bool _hasPending;
    public bool HasPending { get => _hasPending; private set => Set(ref _hasPending, value); }

    /// <summary>The newest finished print not yet saved or dismissed.</summary>
    public StagedJob? PendingSave
    {
        get => _pending;
        set
        {
            _pending = value;
            HasPending = value != null;
            // More than one print can finish before you save: say how many wait behind the one shown, or they stay
            // invisible until the 7-day clean-up removes them.
            var waiting = value == null ? 0 : Math.Max(0, Staging.Pending(Name).Count - 1);
            PendingText = PendingLine(value, waiting);
        }
    }

    /// <summary>The banner's line: the print that finished, and how many more wait behind it.</summary>
    public static string PendingLine(StagedJob? job, int waiting) =>
        job == null ? "" : $"{job.DisplayName} finished {Ago(job.Info.Ended ?? job.Info.Started)}" +
                             (waiting > 0 ? $" · {waiting} more waiting" : "");

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 2 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
             : d.TotalDays < 1 ? $"at {t:h:mm tt}" : $"on {t:ddd MMM d}";
    }

    public void RequestSave()
    {
        if (_pending != null) SaveRequested?.Invoke(this, _pending);
        else if (RemotePending != null) RemoteSaveRequested?.Invoke(this, RemotePending);
    }

    /// <summary>Client: the newest finished print on the server waiting for Save / Don't save for this printer.</summary>
    public PendingJob? RemotePending { get; private set; }
    public event Action<PrinterViewModel, PendingJob>? RemoteSaveRequested;

    public void SetRemotePending(PendingJob? job)
    {
        RemotePending = job;
        if (_pending != null) return;
        HasPending = job != null;
        PendingText = job == null ? "" : $"{job.Name} finished {Ago(job.Ended ?? job.Started)}";
    }

    /// <summary>Called by the save window once the print is saved (or added as a reprint).</summary>
    public void PendingHandled(StagedJob job)
    {
        Staging.Discard(job);
        PendingSave = Staging.Pending(Name).FirstOrDefault();
    }

    async void DiscardPending()
    {
        if (_pending == null && RemotePending is { } rj)
        {
            try { await HubClient.DiscardPendingAsync(rj.Id); } catch (Exception e) { Log.Warn($"{Name}: couldn't tell the server not to save {rj.Name}", e); }
            SetRemotePending(null);
            App.SyncPendingSoon();
            return;
        }
        if (_pending == null) return;
        Staging.Discard(_pending);
        PendingSave = Staging.Pending(Name).FirstOrDefault();
    }

    async void BeginStaging(string file)
    {
        if (App.Settings.IsClient) return;   // the server stages it
        if (Staging.IsTest(file)) { _job = null; return; }   // a calibration test: nothing to save afterwards
        if (_job != null && _job.Info.File == file && _job.Info.Status == "printing") return;
        try { _job = await Staging.BeginAsync(_mr, Name, _config.MoonrakerPort, file); }
        catch { _job = null; }
    }

    /// <summary>
    /// A print ended: (printer, file, state, seconds, filament mm). Return true if it was a Gallery print that
    /// has been recorded (then there's no Save to Gallery offer and no regular notification).
    /// </summary>
    public Func<PrinterViewModel, string, string, double, double, bool>? JobEnded { get; set; }

    /// <summary>A print's first layer is finished: (printer, file on the printer).</summary>
    public event Action<PrinterViewModel, string>? FirstLayerDone;

    public void RaiseAlert(AlertKind kind, string title, string body) => Raise(kind, title, body);

    /// <summary>Tests only: run Update() on the injected Moonraker state without a printer on the network.</summary>
    internal void RefreshForTests() => Update();

    void DiscardStaging(string file)
    {
        var job = _job ?? Staging.All().FirstOrDefault(j => j.Info.Printer == Name && j.Info.Status == "printing" && j.Info.File == file);
        _job = null;
        if (job != null && job.Info.File == file) Staging.Discard(job);
    }

    // ---- plate pool banner ("Plate 3 done · clear the bed, start the next one") ------------

    string _nextUp = "";
    bool _hasNextUp;
    public string NextUpText { get => _nextUp; private set => Set(ref _nextUp, value); }
    public bool HasNextUp { get => _hasNextUp; private set => Set(ref _hasNextUp, value); }
    public RelayCommand? StartNextCommand { get; private set; }
    public RelayCommand? OpenQueueCommand { get; private set; }

    string _keepText = "";
    public string KeepText { get => _keepText; private set => Set(ref _keepText, value); }
    bool _hasKeepAsk;
    public bool HasKeepAsk { get => _hasKeepAsk; private set => Set(ref _hasKeepAsk, value); }
    public RelayCommand? KeepCommand { get; private set; }
    public RelayCommand? DontKeepCommand { get; private set; }

    /// <summary>A Library print finished well: Keep its settings for Print again, or Don't keep. Null text: no ask.</summary>
    public void SetKeepAsk(string? text, Action? keep, Action? dontKeep)
    {
        KeepText = text ?? "";
        HasKeepAsk = text != null;
        KeepCommand = keep == null ? null : new RelayCommand(keep);
        DontKeepCommand = dontKeep == null ? null : new RelayCommand(dontKeep);
        OnPropertyChanged(nameof(KeepCommand));
        OnPropertyChanged(nameof(DontKeepCommand));
    }

    string _nextTitle = "", _nextDetail = "";
    /// <summary>"Next: Wrapping Paper Clip".</summary>
    public string NextTitle { get => _nextTitle; private set => Set(ref _nextTitle, value); }
    /// <summary>"6m, then 3 more waiting".</summary>
    public string NextDetail { get => _nextDetail; private set => Set(ref _nextDetail, value); }
    ImageSource? _nextPicture;
    public ImageSource? NextPicture { get => _nextPicture; private set => Set(ref _nextPicture, value); }
    /// <summary>Gives the next plate a start time, or null when it can't have one from here.</summary>
    public Action<System.Windows.FrameworkElement>? StartNextLater { get; private set; }
    public bool HasStartLater => StartNextLater != null;

    static readonly System.Text.RegularExpressions.Regex NextLine = new(
        @"^(?:Next|Starts (?<at>.+?)): (?<what>.+?)(?: \((?<dur>[^()]+)\))?(?: · (?<more>\d+) more waiting)?\. (?:Clear|Keep) the bed", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The next-plate line as the card shows it, in two parts (a client gets it from the server as one).</summary>
    internal static (string Title, string Detail) NextParts(string text)
    {
        var m = NextLine.Match(text);
        if (!m.Success) return (text, "");
        var (at, dur, more) = (m.Groups["at"].Value, m.Groups["dur"].Value, m.Groups["more"].Value);
        var detail = at.Length > 0 ? $"Starts by itself {(char.IsDigit(at[0]) ? "at " : "")}{at}" + (dur.Length > 0 ? $", takes {dur}" : "")
                   : dur + (more.Length > 0 ? (dur.Length > 0 ? ", then " : "") + $"{more} more waiting" : "");
        return ("Next: " + m.Groups["what"].Value, detail);
    }

    public void SetNextUp(string? text, Action? startNext, Action? openQueue, ImageSource? picture = null, Action<System.Windows.FrameworkElement>? later = null)
    {
        NextUpText = text ?? "";
        (NextTitle, NextDetail) = NextParts(NextUpText);
        NextPicture = picture;
        StartNextLater = later;
        OnPropertyChanged(nameof(HasStartLater));
        HasNextUp = text != null;
        StartNextCommand = startNext == null ? null : new RelayCommand(startNext);
        OpenQueueCommand = openQueue == null ? null : new RelayCommand(openQueue);
        OnPropertyChanged(nameof(StartNextCommand));
        OnPropertyChanged(nameof(OpenQueueCommand));
        SayHeadline();
    }

    /// <summary>The print ended. Finished: keep it for Save / Don't save. Failed or cancelled: nothing is kept.</summary>
    void EndStaging(string state, JsonObject? ps, string file)
    {
        // Pick up a job staged before a restart.
        if (App.Settings.IsClient) { App.SyncPendingSoon(); return; }
        var job = _job ?? Staging.All().FirstOrDefault(j => j.Info.Printer == Name && j.Info.Status == "printing" && j.Info.File == file);
        _job = null;
        if (job == null || job.Info.File != file) return;
        if (state != "complete" || Staging.IsTest(file)) { Staging.Discard(job); return; }

        job.Info.Status = "finished";
        job.Info.Ended = DateTime.Now;
        job.Info.PrintSeconds = J.Num(ps?["print_duration"]) ?? 0;
        job.Info.FilamentMm = J.Num(ps?["filament_used"]) ?? 0;
        job.Save();
        _ = Staging.EnsureGcodeAsync(job);
        PendingSave = job;
        TrashPhotos();
    }

    /// <summary>Phone photos are failure photos: once the printer gets a good print, they go to the trash.</summary>
    void TrashPhotos()
    {
        var dir = _config.PhotoFolder;
        if (!App.Settings.TrashPhotosAfterSuccess || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        Task.Run(() =>
        {
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch { }
            }
        });
    }

    // ---- Filament moves: load / unload, one at a time, in order ----------------------------

    public sealed class MoveJob : ObservableObject
    {
        public required string Label { get; init; }
        public required string Script { get; init; }
        string _status = "waiting", _error = "";
        public string Status
        {
            get => _status;
            set { Set(ref _status, value); OnPropertyChanged(nameof(Text)); OnPropertyChanged(nameof(Icon)); OnPropertyChanged(nameof(IconBrush)); OnPropertyChanged(nameof(Waiting)); OnPropertyChanged(nameof(Failed)); }
        }
        public string Error { get => _error; set { Set(ref _error, value); OnPropertyChanged(nameof(Text)); } }
        public bool Waiting => Status == "waiting";
        /// <summary>Stays in the list until dismissed (so the reason isn't missed).</summary>
        public bool Failed => Status == "failed";
        public string Text => Status switch
        {
            "running" => $"{Label}…",
            "failed" => $"{Label}: {Error}",
            "waiting" => $"{Label}  ·  waiting",
            _ => Label,
        };
        /// <summary>Segoe Fluent glyph: playing, clock, check, error.</summary>
        public string Icon => Status switch { "running" => "", "waiting" => "", "done" => "", _ => "" };
        public Brush IconBrush => Status switch { "running" => Colors2.Blue, "done" => Colors2.Green, "failed" => Colors2.Red, _ => Colors2.Gray };
    }

    /// <summary>Loads/unloads for this printer. They run one after another; waiting ones can be cancelled.</summary>
    public ObservableCollection<MoveJob> Moves { get; } = new();
    bool _movesRunning;
    string _movesText = "";
    public string MovesText { get => _movesText; private set => Set(ref _movesText, value); }

    readonly EjectWatch _eject = new();
    string _ejectNote = "";
    /// <summary>While spools are being ejected: don't put new ones in yet. "" otherwise.</summary>
    public string EjectNote { get => _ejectNote; private set => Set(ref _ejectNote, value); }
    void UpdateEjectNote() => EjectNote = IsOnline && _eject.Running(DateTime.UtcNow) ? EjectWatch.Note : "";

    public void EnqueueMove(string label, string script)
    {
        if (BedDrying) { ErrorText = SpoolOnBed; return; }
        if (Moves.Any(m => m.Script == script && m.Status is "waiting" or "running")) return;   // already queued
        Moves.Add(new MoveJob { Label = label, Script = script });
        UpdateMovesText();
        if (!_movesRunning) ProcessMoves();
    }

    /// <summary>The printer can eject spools (newer MultiACE).</summary>
    public bool CanEject => Ace?["eject_lock"] != null;

    /// <summary>The slot is locked against eject (MultiACE's eject_lock, "ace_slot"): Eject all skips it, and so does a
    /// plain eject.</summary>
    public bool IsEjectLocked(int ace, int slot) =>
        (Ace?["eject_lock"] as JsonArray)?.Any(x => J.Str(x) == $"{ace}_{slot}") == true;

    /// <summary>Locks or unlocks a slot against eject. The printer keeps it; the next status shows it.</summary>
    public async Task SetEjectLockAsync(int ace, int slot, bool locked)
    {
        if (!Features.MultiAce) throw new InvalidOperationException("This printer doesn't offer that.");
        await GcodeAsync($"ACE_SET_EJECT_LOCK ACE={ace} SLOT={slot} LOCK={(locked ? 1 : 0)}", 30);
        Log.Info($"{Name}: ACE {ace + 1} slot {slot + 1} {(locked ? "locked against" : "unlocked for")} eject");
    }

    /// <summary>Not printing, online: loads, unloads and ejects can be queued.</summary>
    public bool CanMoveFilament => IsOnline && PrintState is not ("printing" or "paused") && !BedDrying;

    /// <summary>Winds a spool out of its slot (a head it feeds is unloaded first).</summary>
    public void EnqueueEject(int ace, int slot)
    {
        if (!Features.MultiAce) { ErrorText = "This printer doesn't offer that."; return; }
        EnqueueMove(AceUnits.Count > 1 ? $"Eject ACE {ace + 1} slot {slot + 1}" : $"Eject slot {slot + 1}", $"ACE_EJECT ACE={ace} SLOT={slot}");
    }

    /// <summary>Unload every toolhead back to the ACE. No question asked: it's easy to undo, and waits in the queue
    /// where it can still be cancelled.</summary>
    public void UnloadAll()
    {
        if (!Features.MultiAce) { ErrorText = "This printer doesn't offer that."; return; }
        EnqueueMove("Unload all toolheads", "ACE_UNLOAD_ALL_HEADS");
    }

    /// <summary>Wind every spool out of one ACE (heads it feeds are unloaded first; locked slots stay).</summary>
    public void EjectAll(int ace)
    {
        if (!Features.MultiAce) { ErrorText = "This printer doesn't offer that."; return; }
        EnqueueMove(AceUnits.Count > 1 ? $"Eject all from ACE {ace + 1}" : "Eject all spools", $"ACE_EJECT_ALL ACE={ace}");
    }

    /// <summary>Takes a waiting move out of the queue, or a failed one off the list.</summary>
    public void CancelMove(MoveJob m)
    {
        if (m.Status is not ("waiting" or "failed")) return;
        Moves.Remove(m);
        UpdateMovesText();
    }

    async void ProcessMoves()
    {
        _movesRunning = true;
        try
        {
            while (Moves.FirstOrDefault(m => m.Status == "waiting") is { } job)
            {
                if (!IsOnline || PrintState is "printing")
                {
                    job.Status = "failed";
                    job.Error = !IsOnline ? "printer offline" : "it's printing";
                    UpdateMovesText();
                    continue;
                }
                job.Status = "running";
                UpdateMovesText();
                // Light on first: the printer runs one command at a time, so a Light press during the move would wait minutes.
                if (HasLight && !LightOn)
                {
                    try { await GcodeAsync(LightScript(true), timeoutSeconds: 15); LightOn = true; }
                    catch { }   // no light is no reason to skip the move
                    await SetPlugAsync(true);   // the smart plug follows the chamber light
                }
                try
                {
                    // Moonraker answers when the macro has finished (a swap takes minutes).
                    await GcodeAsync(job.Script, timeoutSeconds: 20 * 60);
                    job.Status = "done";
                    // Worked this time: earlier failures of the same move are old news.
                    foreach (var old in Moves.Where(m => m != job && m.Failed && m.Script == job.Script).ToList()) Moves.Remove(old);
                }
                catch (Exception e)
                {
                    job.Status = "failed";
                    job.Error = e.Message is "Disconnected" or "Not connected" ? "lost contact; check the printer" : e.Message;
                }
                UpdateMovesText();
                await RefreshAceAsync();
            }
        }
        finally { _movesRunning = false; }

        // Finished ones fade from the list after a while.
        await Task.Delay(TimeSpan.FromSeconds(20));
        foreach (var m in Moves.Where(m => m.Status == "done").ToList()) Moves.Remove(m);
        UpdateMovesText();
    }

    void UpdateMovesText()
    {
        var running = Moves.FirstOrDefault(m => m.Status == "running");
        var waiting = Moves.Count(m => m.Status == "waiting");
        MovesText = running == null ? (waiting > 0 ? $"{waiting} filament move{(waiting == 1 ? "" : "s")} waiting" : "")
                  : $"{running.Label}…" + (waiting > 0 ? $"  ·  then {waiting} more" : "");
        _eject.Queue(running?.Script.StartsWith("ACE_EJECT", StringComparison.Ordinal) == true);
        UpdateEjectNote();
    }

    // ---- Spools (MultiACE's spool table: grams left, pressure advance per nozzle) ------------

    /// <summary>The spool bound under a MultiACE key ("0_2" = ACE 1 slot 3, "h1" = a head fed by hand), or null.</summary>
    JsonObject? SpoolAt(string key) => BoundId(key) is { } id ? (Obj("ace")?["spools"] as JsonObject)?[id] as JsonObject : null;
    string? BoundId(string key) => (Obj("ace")?["spool_binding"] as JsonObject)?[key]?.ToString() is { Length: > 0 } id ? id : null;

    public JsonObject? SpoolForSlot(int ace, int slot) => SpoolAt($"{ace}_{slot}");
    public string? SpoolIdForSlot(int ace, int slot) => SpoolAt($"{ace}_{slot}") != null ? BoundId($"{ace}_{slot}") : null;

    /// <summary>The id of the spool feeding this head (see <see cref="SpoolFor"/>), or null.</summary>
    public string? SpoolIdFor(int head)
    {
        if (head < 0 || head >= Tools.Count) return null;
        var key = Tools[head].Slot is { } s ? $"{s.AceIndex}_{s.SlotIndex}" : $"h{head}";
        return SpoolAt(key) != null ? BoundId(key) : null;
    }

    /// <summary>The spool feeding this head:the one bound to its ACE slot, or to the head itself. Null without one
    /// (or on firmware without spools).</summary>
    public JsonObject? SpoolFor(int head)
    {
        if (head < 0 || head >= Tools.Count) return null;
        return Tools[head].Slot is { } s ? SpoolAt($"{s.AceIndex}_{s.SlotIndex}") : SpoolAt($"h{head}");
    }

    /// <summary>The Spools tab's code for the spool on a head: the chip ID in its entry, else the one its ACE slot reads
    /// (an entry MultiACE made from a tag holds only the product code).</summary>
    public string? SpoolCodeFor(int head)
    {
        if (SpoolFor(head) is not JsonObject sp) return null;
        if (SpoolBook.Codes(J.Str(sp["sku"])).FirstOrDefault(SpoolBook.OwnCode) is { } c) return c;
        return Tools[head].Slot is { } s ? SpoolBook.SlotChip($"{s.AceIndex}_{s.SlotIndex}", SpoolBook.SlotCodes(Ace?["aces"] as JsonArray)) : null;
    }

    /// <summary>Grams left on a spool (MultiACE's estimate from what it has printed), or null when unknown.</summary>
    public static double? GramsLeft(JsonObject? spool) => J.Num(spool?["weight_g"]);

    /// <summary>The printer's nozzle key for spool pressure-advance values ("0.4_standard"), or null.</summary>
    public string? NozzleKey => (Obj("ace")?["nozzle_keys"] as JsonArray)?.Select(k => k?.ToString()).FirstOrDefault(k => !string.IsNullOrEmpty(k));

    /// <summary>The pressure advance the ACE has stored on the spool feeding this toolhead, for this printer's nozzle, or null.</summary>
    public double? SpoolPaFor(int head) =>
        SpoolFor(head) is JsonObject sp && NozzleKey is { } k && sp["pa_matrix"] is JsonObject pa && J.Num(pa[k]) is { } v && v > 0 ? v : null;

    /// <summary>Stores a pressure-advance value on a spool, so MultiACE uses it whenever that spool loads.</summary>
    public Task SetSpoolPressureAdvanceAsync(string spoolId, string nozzleKey, double value)
    {
        if (!Features.MultiAce) throw new InvalidOperationException("This printer doesn't offer that.");
        return GcodeAsync(FormattableString.Invariant($"ACE_SPOOL_PA ID={spoolId} KEY={nozzleKey} VALUE={value:0.####}"));
    }

    // ---- Chamber light ---------------------------------------------------------------------

    bool _lightOn, _hasLight;
    public bool LightOn
    {
        get => _lightOn;
        private set
        {
            if (!Set(ref _lightOn, value)) return;
            OnPropertyChanged(nameof(LightTip));
            FollowPlug();
        }
    }
    public bool HasLight { get => _hasLight; private set => Set(ref _hasLight, value); }

    string _lightPending = "";
    /// <summary>Set while a Light press waits behind a long command: "On after the current unload".</summary>
    public string LightPending { get => _lightPending; private set { Set(ref _lightPending, value); OnPropertyChanged(nameof(LightTip)); } }
    public string LightTip => LightPending.Length > 0 ? LightPending
        : HasPlug && PlugOn is { } plug ? $"Chamber light · plug {(plug ? "on" : "off")}"
        : "Chamber light";

    static string LightScript(bool on) => $"SET_LED LED=cavity_led WHITE={(on ? 1 : 0)}";

    // ---- Smart plug (a Shelly plug that follows the chamber light) -----------------------------

    ShellyPlug? _plug;
    string? _plugAddress;
    readonly SemaphoreSlim _plugLock = new(1, 1);
    bool? _plugOn;
    string _plugNote = "";

    /// <summary>A smart plug is set for this printer.</summary>
    public bool HasPlug => _plug != null;
    /// <summary>
    /// Only the server (or a PC on its own) switches the plug: a laptop may be on another network, and two PCs that
    /// see the light a moment apart would switch it back and forth.
    /// </summary>
    static bool DrivesPlug => !App.Settings.IsClient;
    /// <summary>The plug's real state, read from the plug (null: no answer yet or not set).</summary>
    public bool? PlugOn
    {
        get => _plugOn;
        private set
        {
            if (!Set(ref _plugOn, value)) return;
            OnPropertyChanged(nameof(PlugStateText));
            OnPropertyChanged(nameof(LightTip));
        }
    }
    public string PlugStateText => !HasPlug ? "No plug set" : !DrivesPlug ? "The server switches the plug"
        : PlugOn is true ? "Plug is on" : PlugOn is false ? "Plug is off" : "No answer yet";
    /// <summary>What went wrong with the plug last time ("" when it answered or none is set).</summary>
    public string PlugNote { get => _plugNote; private set => Set(ref _plugNote, value); }

    void ReloadPlug()
    {
        var text = _config.PlugHost?.Trim() ?? "";
        if (text == (_plugAddress ?? "")) return;
        _plugAddress = text;
        string? err = null;
        _plug = text.Length == 0 ? null : ShellyPlug.TryCreate(text, out err);
        _plugOn = null;
        PlugNote = text.Length == 0 || _plug != null ? "" : err ?? $"\"{text}\" doesn't look like an address.";
        OnPropertyChanged(nameof(HasPlug));
        OnPropertyChanged(nameof(PlugOn));
        OnPropertyChanged(nameof(PlugStateText));
        OnPropertyChanged(nameof(LightTip));
    }

    /// <summary>Saves the plug's address with this printer's settings (null or empty: no plug). Returns an error for a bad address.</summary>
    public string? SetPlugAddress(string? address)
    {
        var text = (address ?? "").Trim();
        if (text.Length > 0 && ShellyPlug.TryCreate(text, out var err) == null) return err ?? "That isn't a valid plug address.";
        _config.PlugHost = text.Length == 0 ? null : text;
        ReloadPlug();
        App.Settings.Save();
        Log.Info($"{Name}: smart plug {(text.Length == 0 ? "removed" : "at " + text)}");
        if (HasPlug) _ = RefreshPlugAsync();
        return null;
    }

    /// <summary>The chamber light changed: make the plug follow it when the printer is online and has a light.</summary>
    void FollowPlug()
    {
        if (_plug != null && DrivesPlug && IsOnline && HasLight) _ = SetPlugAsync(LightOn);
    }

    /// <summary>Switches the plug (no-op without one, or when its real state is already that). Never throws.</summary>
    public async Task SetPlugAsync(bool on)
    {
        if (_plug is not { } plug || !DrivesPlug) return;
        await _plugLock.WaitAsync();
        try
        {
            if (_plugOn == on) return;
            try { await plug.SetAsync(on); PlugOn = on; PlugNote = ""; }
            catch (Exception e) { PlugNote = e.Message; Log.Warn($"{Name}: smart plug didn't switch: {e.Message}"); }
        }
        finally { _plugLock.Release(); }
    }

    /// <summary>
    /// Reads the plug's real state and, when the printer's chamber light is known, switches the plug to match it.
    /// Called every few seconds, on the light's changes, and by the Smart plug tab's Check now button.
    /// </summary>
    public async Task RefreshPlugAsync()
    {
        if (_plug is not { } plug || !DrivesPlug) return;
        if (!await _plugLock.WaitAsync(0)) return;   // a check is already running
        try
        {
            bool actual;
            try { actual = await plug.GetStateAsync(); PlugNote = ""; }
            catch (Exception e) { PlugNote = PlainError.Text(e); PlugOn = null; return; }
            if (IsOnline && HasLight && actual != LightOn)
            {
                try { await plug.SetAsync(LightOn); actual = LightOn; PlugNote = ""; }
                catch (Exception e) { PlugNote = e.Message; Log.Warn($"{Name}: smart plug didn't follow the light: {e.Message}"); }
            }
            PlugOn = actual;
        }
        finally { _plugLock.Release(); }
    }

    /// <summary>What the printer is busy with, as in "after the current …", or null when it's free.</summary>
    string? BusyWith()
    {
        if (Moves.FirstOrDefault(m => m.Status == "running") is { } m)
            return m.Label.StartsWith("Unload", StringComparison.OrdinalIgnoreCase) ? "unload"
                 : m.Label.StartsWith("Load", StringComparison.OrdinalIgnoreCase) ? "load"
                 : m.Label.StartsWith("Eject", StringComparison.OrdinalIgnoreCase) ? "eject" : "filament move";
        return AceMoving ? "filament move" : null;
    }

    RelayCommand? _lightCommand;
    public RelayCommand LightCommand => _lightCommand ??= new RelayCommand(() =>
    {
        if (LightPending.Length > 0) return;   // already waiting its turn
        var on = !LightOn;
        if (BusyWith() is not { } busy)
        {
            Run("Light", async () =>
            {
                await GcodeAsync(LightScript(on));
                await SetPlugAsync(on);   // the smart plug follows the chamber light
            });
            return;
        }
        // It queues behind the running command; say so rather than seeming to do nothing.
        LightPending = $"{(on ? "On" : "Off")} after the current {busy}";
        _ = LightLaterAsync(on);
    });

    async Task LightLaterAsync(bool on)
    {
        try
        {
            await GcodeAsync(LightScript(on), timeoutSeconds: 20 * 60);
            LightOn = on;
            await SetPlugAsync(on);
        }
        catch (Exception e)
        {
            ErrorText = $"Light failed: {PlainError.Text(e)}";
            _ = Task.Delay(10_000).ContinueWith(_ => ErrorText = "", TaskScheduler.FromCurrentSynchronizationContext());
        }
        finally { LightPending = ""; }
    }

    // ---- Printing a Gallery project --------------------------------------------------------

    static readonly System.Net.Http.HttpClient Upload = new() { Timeout = TimeSpan.FromMinutes(30) };

    /// <summary>Free to start a print: online, not printing or paused, MultiACE not moving filament.</summary>
    public bool CanStartPrint => IsOnline && PrintState is not ("printing" or "paused") && !AceMoving && !BedDrying;

    string _bedDry = "";
    /// <summary>"Drying on the bed: 50° · 3 h left" while a spool lies on the bed, else "".</summary>
    public string BedDryText { get => _bedDry; set { if (Set(ref _bedDry, value)) OnPropertyChanged(nameof(BedDrying)); } }
    public bool BedDrying => _bedDry.Length > 0;
    const string SpoolOnBed = "A spool is drying on the bed: filament moves wait until it's off.";

    /// <summary>Size of a file on the printer (gcodes root), or null if it isn't there.</summary>
    public async Task<long?> FileSizeAsync(string path)
    {
        try
        {
            var meta = await _mr.CallAsync("server.files.metadata", new JsonObject { ["filename"] = path });
            return (long?)J.Num(meta?["size"]);
        }
        catch { return null; }
    }

    /// <summary>The last bytes of a file on the printer (gcodes root) as text, or null if they can't be read.</summary>
    public async Task<string?> FileTailAsync(string path, int bytes)
    {
        try
        {
            var url = new Uri(_mr.HttpBase, "server/files/gcodes/" + string.Join("/", path.Split('/').Select(Uri.EscapeDataString)));
            using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(null, bytes);
            using var resp = await Upload.SendAsync(req, System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
            // Only a real tail counts: a server that ignores Range would send the whole file.
            if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent) return null;
            return System.Text.Encoding.UTF8.GetString(await resp.Content.ReadAsByteArrayAsync());
        }
        catch { return null; }
    }

    /// <summary>
    /// Uploads a gcode file to a path under gcodes/ on the printer. Progress is 0..1. <paramref name="tag"/>: bytes to insert
    /// on the way (the OrcaSlicer line, see <see cref="GcodeHeader"/>); the local file isn't changed.
    /// </summary>
    public async Task UploadAsync(string localPath, string remote, IProgress<double> progress, (byte[] Insert, long At)? tag = null,
                                  (byte[] Insert, long At)? tail = null)
    {
        Stream raw = File.OpenRead(localPath);
        // Two inserts at most: the header line near the top, and the after-print block near the end (tail sits further in,
        // so the header's place is the same in both streams).
        Stream inner = tail is { } e ? new InsertedStream(raw, e.Insert, e.At) : raw;
        await using var file = tag is { } t ? new InsertedStream(inner, t.Insert, t.At) : inner;
        var content = new System.Net.Http.MultipartFormDataContent
        {
            { new System.Net.Http.StringContent("gcodes"), "root" },
        };
        var slash = remote.LastIndexOf('/');
        if (slash > 0) content.Add(new System.Net.Http.StringContent(remote[..slash]), "path");
        var body = new System.Net.Http.StreamContent(new ProgressStream(file, progress), 256 * 1024);
        body.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        content.Add(body, "file", remote[(slash + 1)..]);
        using var resp = await Upload.PostAsync(new Uri(_mr.HttpBase, "server/files/upload"), content);
        if (!resp.IsSuccessStatusCode)
            throw new MoonrakerException($"upload failed (HTTP {(int)resp.StatusCode}): {await resp.Content.ReadAsStringAsync()}");
    }

    /// <summary>Each toolhead's own offsets (X, Y) as the printer has them now, or null when it doesn't answer.</summary>
    public async Task<double[][]?> ToolheadOffsetsAsync()
    {
        try
        {
            string[] heads = ["extruder", "extruder1", "extruder2", "extruder3"];
            var ask = new JsonObject();
            foreach (var h in heads) ask[h] = new JsonArray("extruder_offset");
            var status = (await _mr.CallAsync("printer.objects.query", new JsonObject { ["objects"] = ask }))?["status"];
            return status == null ? null : [.. heads.Select(h => status[h]?["extruder_offset"] is JsonArray a ? new[] { J.Num(J.At(a, 0)) ?? 0, J.Num(J.At(a, 1)) ?? 0 } : [0, 0])];
        }
        catch (Exception e) { Log.Warn($"{Name}: its toolhead offsets couldn't be read: {e.Message}"); return null; }
    }

    /// <summary>
    /// Makes sure gcode T0 prints with toolhead 0, T1 with 1, and so on. Snapmaker's slicer can leave a
    /// custom map behind on the printer, which would silently swap colors.
    /// </summary>
    public async Task ResetToolMapAsync()
    {
        if (IsKobra) return;   // SET_PRINT_EXTRUDER_MAP is a U1 macro
        var table = Obj("print_task_config")?["extruder_map_table"] as JsonArray;
        for (var i = 0; i < 4; i++)
        {
            var mapped = (int)(J.Num(J.At(table, i)) ?? i);
            if (mapped != i) await GcodeAsync($"SET_PRINT_EXTRUDER_MAP CONFIG_EXTRUDER={i} MAP_EXTRUDER={i}");
        }
    }

    // Bed levelling before each print is forced on the printer itself (firmware-config → Force Bed Mesh Calibration),
    // so it applies however a print is started; the Print window's Off can do nothing there.
    // The U1 print options picked for this printer (Print window, remembered in settings.json) go in one
    // SET_PRINT_PREFERENCES line right before the start: only the chosen ones, never for a Kobra, a calibration test
    // or a printer that is printing or paused. A line the printer refuses throws, so the print doesn't start.
    /// <returns>The file that was started. A Kobra can't start one in a folder, so there it's a copy outside it.</returns>
    public async Task<string> StartPrintAsync(string path, PrintOptionPrefs? options = null, bool calibration = false)
    {
        var prefs = calibration ? new PrintOptionPrefs() : options ?? PrintOptions.For(App.Settings, Name);
        if (IsKobra && path.Contains('/'))
        {
            var copy = PrintService.RemoteName(kobra: true, path);
            await PrinterFiles.CopyAsync(_mr, path, copy);
            path = copy;
        }
        await PrintOptions.BeforeStartAsync(IsKobra, PrintState, calibration, prefs,
            async line => await GcodeAsync(line),
            async () => await _mr.CallAsync("printer.print.start", new JsonObject { ["filename"] = path }, timeoutSeconds: 60));
        return path;
    }

    /// <summary>Wraps a file stream to report how much has been read (for upload progress).</summary>
    sealed class ProgressStream(Stream inner, IProgress<double> progress) : Stream
    {
        long _read;
        public override bool CanRead => true;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            Report(n);
            return n;
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var n = await inner.ReadAsync(buffer, ct);
            Report(n);
            return n;
        }
        void Report(int n)
        {
            _read += n;
            if (inner.Length > 0) progress.Report((double)_read / inner.Length);
        }
    }

    // ---- ACE control (used by the slot and dryer windows) --------------------------------

    public MultiAceApi MultiAce { get; private set; } = null!;

    /// <summary>MultiACE's live object (swap state, head_source, units, tag_op, …). UI thread only.</summary>
    public JsonObject? Ace => Obj("ace");

    /// <summary>A page of the printer's own web interface ("multiace/", "firmware-config/").</summary>
    public string WebUrl(string path) => $"http://{Host}{(_webPort == 80 ? "" : ":" + _webPort)}/{path}";

    public string PrintState => IsOnline ? J.Str(Obj("print_stats")?["state"]) ?? "" : "";

    /// <summary>MultiACE is moving filament (a swap, a load/unload, unload-all).</summary>
    public bool AceMoving => J.Bool(Ace?["swap_in_progress"]) || J.Bool(Ace?["unload_all_active"]);

    /// <summary>Runs G-code; Moonraker answers when it has finished (a filament swap takes minutes).</summary>
    public Task<JsonNode?> GcodeAsync(string script, int timeoutSeconds = 120) =>
        _mr.CallAsync("printer.gcode.script", new JsonObject { ["script"] = script }, timeoutSeconds);

    /// <summary>Loads a slot into a toolhead (queued, one move at a time).</summary>
    public void EnqueueLoad(int ace, int slot, int head)
    {
        if (!Features.MultiAce) { ErrorText = "This printer doesn't offer that."; return; }
        EnqueueMove($"Load slot {slot + 1} into T{head}", $"ACE_LOAD_HEAD HEAD={head} ACE={ace}" + (J.Str(Ace?["mode"]) == "head" ? $" SLOT={slot}" : ""));
    }

    /// <summary>Unloads a toolhead back to its slot (queued).</summary>
    public void EnqueueUnload(int head)
    {
        if (!Features.MultiAce) { ErrorText = "This printer doesn't offer that."; return; }
        EnqueueMove($"Unload T{head}", $"ACE_UNLOAD_HEAD HEAD={head}");
    }

    /// <summary>
    /// Sets what's in an ACE slot by hand (MultiACE's slot override), keeps a spool bound to the slot in step, and waits
    /// until MultiACE has it. Used by the Filament window and the phone. <paramref name="color"/> is "#RRGGBB".
    /// False when the slot is still tied to what looks like another spool: that one's record is left as it was.
    /// </summary>
    public async Task<bool> SaveSlotAsync(int ace, int slot, string material, string brand, string subtype, string color)
    {
        if (!Features.MultiAce) throw new InvalidOperationException("This printer doesn't offer that.");
        (material, subtype) = SlotMaterial.Split(material, subtype);   // "PLA+ 2.0" → PLA, Plus 2.0
        material = material.ToUpperInvariant();
        brand = brand.Trim() is { Length: > 0 } b ? b : "Generic";
        if (material.Length == 0) throw new ArgumentException("Pick a material.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) throw new ArgumentException("That isn't a color.");
        static string Q(string s) => s.Replace("\"", "");
        var another = LooksLikeAnotherSpool(ace, slot, material, brand, subtype, color);
        await MultiAce.SaveSlotAsync(ace, slot, material, brand, subtype, color);
        // Keep a spool record bound to this slot in step, as MultiACE's own picker does.
        var bound = J.Str((Ace?["spool_binding"] as JsonObject)?[$"{ace}_{slot}"]);
        if (bound != null && another) Log.Info($"{Name}: ACE {ace + 1} slot {slot + 1} saved; spool #{bound}'s record left alone (another spool)");
        else if (bound != null)
            await GcodeAsync($"ACE_SPOOL_SET ID={bound} MATERIAL=\"{Q(material)}\" COLOR={color[1..]} VENDOR=\"{Q(brand)}\" SUBTYPE=\"{Q(subtype)}\"");
        await GcodeAsync("MULTIACE_REFRESH_OVERRIDES");

        var landed = false;
        for (var i = 0; i < 12 && !landed; i++)
        {
            var got = (await SlotOverridesAsync())?[$"{ace}_{slot}"];
            landed = got != null && J.Str(got["material"]) == material && J.Str(got["brand"]) == brand
                     && string.Equals(J.Str(got["color"]), color, StringComparison.OrdinalIgnoreCase);
            if (!landed) await Task.Delay(500);
        }
        if (!landed) throw new MoonrakerException("MultiACE answered, but the slot didn't change");
        // Pull the new info straight away so the spools on the card change now.
        await RefreshAceAsync();
        return !another;
    }

    /// <summary>The slot is still tied to its last spool, and this looks like another one (see <see cref="SlotSpool"/>).</summary>
    public bool LooksLikeAnotherSpool(int ace, int slot, string material, string brand, string subtype, string color)
    {
        var state = J.At((Ace?["aces"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(u => (int)(J.Num(u["idx"]) ?? -1) == ace)?["slots"], slot);
        return SlotSpool.MayBeAnother(SpoolForSlot(ace, slot), J.Str(state?["uid"]) ?? "", material, brand, subtype, color);
    }

    /// <summary>MultiACE's saved hand-set slots ("ace_slot" → material, brand, subtype, color).</summary>
    public async Task<JsonObject?> SlotOverridesAsync()
    {
        if (!Features.MultiAce) return null;
        try
        {
            var url = new Uri(_mr.HttpBase, "server/files/config/extended/multiace/slot_overrides.json");
            return JsonNode.Parse(await MoonrakerClient.Http.GetStringAsync(url)) as JsonObject;
        }
        catch { return null; }
    }

    // ---- notifications ------------------------------------------------------------------

    void Raise(AlertKind kind, string title, string body) => Alert?.Invoke(new PrinterAlert(this, kind, title, body));

    void DetectEvents(bool online, string state, string file, string jobName)
    {
        var ps = Obj("print_stats");
        var layer = (int)(J.Num((ps?["info"] as JsonObject)?["current_layer"]) ?? 0);
        var job = jobName.Length > 0 ? jobName : "The print";

        if (!online)
        {
            // Only worth telling you about if it drops mid-print and stays gone (not a 5-second blip).
            if (_mr.Link == LinkState.Offline && _lastState is "printing" or "paused" && _offlineTimer == null && !_offlineAlerted)
            {
                _offlineTimer = new CancellationTokenSource();
                var ct = _offlineTimer.Token;
                var progress = _lastProgress;
                Task.Delay(TimeSpan.FromSeconds(90), ct).ContinueWith(t =>
                {
                    if (t.IsCanceled) return;
                    _offlineAlerted = true;
                    _offlineTimer = null;
                    Raise(AlertKind.Offline, $"{Name} is offline",
                        $"Lost contact while printing {job} ({progress:P0}). The print may still be running.");
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            return;
        }

        _offlineTimer?.Cancel();
        _offlineTimer = null;
        if (_offlineAlerted)
        {
            _offlineAlerted = false;
            Raise(AlertKind.Offline, $"{Name} is back online", $"Status: {StatusText}.");
        }

        var exceptions = (Obj("exception_manager")?["exceptions"] as JsonArray)?.Where(e => e != null).ToList() ?? new();
        var aceUnits = Obj("ace")?["aces"] as JsonArray;

        if (_lastState == null)
        {
            // First contact: remember how things are now, don't announce them.
            foreach (var e in exceptions) _seenExceptions.Add(e!.ToJsonString());
            for (var u = 0; u < (aceUnits?.Count ?? 0); u++) _aceConnected[u] = J.Bool(aceUnits![u]?["connected"]);
            _lastState = state;
            _lastFile = file;
            _lastLayer = layer;
            _lastProgress = Progress;

            if (state is "printing" or "paused" && file.Length > 0) BeginStaging(file);
            else if (state is "complete" or "cancelled" or "error" && file.Length > 0)
            {
                // It ended while this PC wasn't watching. A Gallery print records itself;
                // anything else gets the usual Save to Gallery offer.
                if (JobEnded?.Invoke(this, file, state, J.Num(ps?["print_duration"]) ?? 0, J.Num(ps?["filament_used"]) ?? 0) == true)
                    DiscardStaging(file);
                else if (Staging.All().Any(j => j.Info.Printer == Name && j.Info.Status == "printing" && j.Info.File == file))
                {
                    EndStaging(state, ps, file);
                    if (state == "complete")
                        Raise(AlertKind.Finished, $"{job} finished", $"Done on {Name} while ForgeControl was closed.");
                }
            }
            return;
        }

        if (state is "printing" or "paused" && file.Length > 0 && (!(_lastState is "printing" or "paused") || file != _lastFile))
            BeginStaging(file);
        var claimed = false;
        if (_lastState is "printing" or "paused" && state is "complete" or "cancelled" or "error" or "standby")
        {
            // Prints started from the Gallery are recorded in their project (and the plate pool moves on);
            // other prints are staged for Save to Gallery.
            claimed = JobEnded?.Invoke(this, file, state, J.Num(ps?["print_duration"]) ?? 0, J.Num(ps?["filament_used"]) ?? 0) == true;
            if (claimed) DiscardStaging(file);
            else EndStaging(state, ps, file);
        }

        var newExceptions = exceptions.Where(e => _seenExceptions.Add(e!.ToJsonString())).Select(e => ExceptionText(e!)).ToList();
        _seenExceptions.IntersectWith(exceptions.Select(e => e!.ToJsonString()));
        var wasActive = _lastState is "printing" or "paused";
        var reason = newExceptions.Count > 0 ? string.Join("; ", newExceptions)
                   : J.Str(ps?["message"]) is { Length: > 0 } m ? m : null;

        if (state != _lastState)
        {
            var took = Fmt.Duration(J.Num(ps?["print_duration"]) ?? 0);
            switch (state)
            {
                case "complete" or "cancelled" or "error" when claimed:
                    break;   // the plate pool sends its own notification
                case "complete" when wasActive:
                    Raise(AlertKind.Finished, $"{job} finished", $"Done on {Name} in {took}.");
                    break;
                case "cancelled" when wasActive && DateTime.Now - _cancelRequested > TimeSpan.FromMinutes(2):
                    Raise(AlertKind.Cancelled, $"{job} was cancelled", $"Stopped on {Name} after {took}.");
                    break;
                case "error":
                    Raise(AlertKind.Failed, $"{job} failed", reason ?? $"{Name} stopped with an error.");
                    newExceptions.Clear();
                    break;
                case "paused" when _lastState == "printing" && DateTime.Now - _pauseRequested > TimeSpan.FromMinutes(2):
                    Raise(AlertKind.Paused, $"{Name} paused", reason ?? $"{job} paused at {Progress:P0}. It needs you.");
                    newExceptions.Clear();
                    break;
            }
        }

        if (newExceptions.Count > 0)
            Raise(AlertKind.Problem, $"{Name}: problem", string.Join("\n", newExceptions));

        for (var u = 0; u < (aceUnits?.Count ?? 0); u++)
        {
            var connected = J.Bool(aceUnits![u]?["connected"]);
            if (_aceConnected.TryGetValue(u, out var was) && was && !connected)
                Raise(AlertKind.Problem, $"{Name}: ACE disconnected",
                    J.Str(aceUnits[u]?["connect_error"]) is { Length: > 0 } err ? err : "The ACE 2 Pro stopped responding.");
            _aceConnected[u] = connected;
        }

        if (state == "printing" && file == _lastFile && _lastLayer == 1 && layer >= 2)
        {
            FirstLayerDone?.Invoke(this, file);
            Raise(AlertKind.FirstLayer, $"{job}: first layer done", $"On {Name}. Have a look before it gets further.");
        }

        _lastState = state;
        _lastFile = file;
        _lastLayer = layer;
        if (state is "printing" or "paused") _lastProgress = Progress;
    }

    static string ExceptionText(JsonNode e)
    {
        if (e is JsonValue v) return v.ToString();
        foreach (var key in new[] { "message", "msg", "description", "reason", "text", "name" })
            if (J.Str(e[key]) is { Length: > 0 } s) return s;
        var code = e["code"] ?? e["id"];
        var json = e.ToJsonString();
        return code != null ? $"Error {code}" : json.Length > 160 ? json[..160] + "…" : json;
    }

    // ---- the finished print's picture --------------------------------------------------------------
    // The printer reports "complete" only after its end routine has lowered the bed, so a picture taken then shows an
    // empty camera view. Instead, over the last layers a picture is kept every few seconds while the nozzle is still at
    // print height (the end routine's big Z move stops it), and the finished alert uses the last one.

    double _printZ;          // highest Z reached while printing (jumps of more than 1 mm don't count: that's the end routine)
    byte[]? _lastLook;
    DateTime _lastLookAt;
    bool _looking;
    string _lookState = "";

    void WatchForFinish(string state, double? layer, double? layers, double progress)
    {
        if (state == "printing" && _lookState is not ("printing" or "paused")) { _printZ = 0; _lastLook = null; }
        _lookState = state;
        if (state != "printing") return;
        if ((Obj("toolhead")?["position"] as JsonArray) is not { Count: >= 3 } pos || J.Num(pos[2]) is not double z) return;
        if (z > _printZ + 1) return;   // lifted above the print: no more pictures of this job
        _printZ = Math.Max(_printZ, z);
        var nearEnd = layers is > 0 ? layer >= layers - 1 : progress >= 0.97;
        if (!nearEnd || _looking || DateTime.Now - _lastLookAt < TimeSpan.FromSeconds(5)) return;
        _looking = true;
        _lastLookAt = DateTime.Now;
        _ = Task.Run(async () =>
        {
            try
            {
                var bytes = await SnapshotBytesAsync();
                var usb = HasUsbCamera ? await SnapshotBytesAsync(CameraFeed.Usb) : null;
                Application.Current?.Dispatcher.BeginInvoke(() => { if (bytes != null) _lastLook = bytes; _lastLookUsb = usb; });
            }
            finally { _looking = false; }
        });
    }

    byte[]? _lastLookUsb;

    /// <summary>The USB camera's picture taken with <see cref="FinishPicture"/>, when the printer has one.</summary>
    public byte[]? FinishPictureUsb => _lastLook != null ? _lastLookUsb : null;

    /// <summary>A picture from each camera the printer has now: ("built-in", bytes), and ("usb", bytes) when there's a USB camera.</summary>
    public async Task<List<(string Camera, byte[] Bytes)>> CameraPicturesAsync()
    {
        var list = new List<(string, byte[])>();
        if (await SnapshotBytesAsync() is { } b) list.Add(("built-in", b));
        if (HasUsbCamera && await SnapshotBytesAsync(CameraFeed.Usb) is { } u) list.Add(("usb", u));
        return list;
    }

    /// <summary>
    /// Reads the color card lying on the plate with the USB camera above it. The chamber light is on meanwhile; it and
    /// the camera's settings go back to how they were.
    /// </summary>
    public async Task<ColorCard.Reading> ReadColorCardAsync()
    {
        if (!HasUsbCamera) throw new InvalidOperationException($"{Name} has no camera above the plate.");
        if (!CanStartPrint || BusyWith() != null) throw new InvalidOperationException($"{Name} is busy. Look at the card when it's done.");
        var light = HasLight && !LightOn;
        async Task Light(bool on)
        {
            await GcodeAsync(LightScript(on), timeoutSeconds: 15);
            LightOn = on;
            await SetPlugAsync(on);   // the smart plug follows the chamber light
        }
        try
        {
            if (light) await Light(true);
            return await BedCamera.ReadCardAsync(WebUrl(CameraFeed.Usb));
        }
        finally
        {
            if (light) try { await Light(false); } catch (Exception e) { Log.Warn($"{Name}: the light wasn't turned off again: {e.Message}"); }
        }
    }

    /// <summary>The last picture of the print taken before the bed was lowered (see above), and when; null when there's none.</summary>
    public (byte[] Bytes, DateTime At)? FinishPicture => _lastLook is { } b ? (b, _lastLookAt) : null;

    async Task<byte[]?> SnapshotBytesAsync(string? camera = null)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var url = CameraFeed.SnapshotUrl(Host, _webPort, _config.Kind, camera).ToString();
            return await MoonrakerClient.Http.GetByteArrayAsync(url, cts.Token);
        }
        catch { return null; }
    }

    /// <summary>
    /// Saves a camera snapshot for a notification. Returns the file path, or null. For a finished print, the last picture
    /// taken before the bed was lowered, when there is one from the last few minutes.
    /// </summary>
    public async Task<string?> SaveSnapshotAsync(bool finished = false)
    {
        try
        {
            var bytes = finished && _lastLook != null && DateTime.Now - _lastLookAt < TimeSpan.FromMinutes(10)
                ? _lastLook : await SnapshotBytesAsync();
            if (bytes == null) return null;
            var dir = Path.Combine(AppSettings.LocalFolder, "alerts");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{SafeName}-{DateTime.Now:yyyyMMdd-HHmmss}.jpg");
            await File.WriteAllBytesAsync(path, bytes);
            return path;
        }
        catch { return null; }
    }

    /// <summary>Writes the current job's slicer thumbnail to disk for a notification. Returns the path, or null.</summary>
    public string? SaveThumbnailFile()
    {
        if (_thumbBytes == null) return null;
        try
        {
            var dir = Path.Combine(AppSettings.LocalFolder, "alerts");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{SafeName}-thumb.png");
            File.WriteAllBytes(path, _thumbBytes);
            return path;
        }
        catch { return null; }
    }

    string SafeName => new(Name.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());

    async Task LoadFileInfoAsync(string file)
    {
        try
        {
            var meta = await _mr.CallAsync("server.files.metadata", new JsonObject { ["filename"] = file });
            if (file != _thumbFile) return;
            _slicerEstimate = J.Num(meta?["estimated_time"]) ?? 0;

            JsonObject? best = null;
            if (meta?["thumbnails"] is JsonArray thumbs)
                foreach (var t in thumbs.OfType<JsonObject>())
                    if (best == null || (J.Num(t["width"]) ?? 0) > (J.Num(best["width"]) ?? 0)) best = t;
            var path = PrinterFiles.ThumbnailPath(Path.GetDirectoryName(file)?.Replace('\\', '/') ?? "", J.Str(best?["relative_path"]));
            if (path == null) return;
            var bytes = await MoonrakerClient.Http.GetByteArrayAsync(_mr.GcodeFileUrl(path));
            if (file != _thumbFile) return;

            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(bytes);
            img.EndInit();
            img.Freeze();
            Thumbnail = img;
            _thumbBytes = bytes;
        }
        catch
        {
            if (file == _thumbFile) _thumbFile = ""; // try again on a later update
        }
    }

    // ---- actions ------------------------------------------------------------------------

    /// <summary>
    /// Skips one part of the running print: checks it again against the printer (see <see cref="SkipParts.SkipAsync"/>),
    /// sends EXCLUDE_OBJECT NAME=<name> and waits for the printer to confirm. Never for a Kobra or a printer without
    /// exclude_object.
    /// </summary>
    public Task<SkipParts.Result> SkipPartAsync(string name, SkipParts.PrintIdentity openedOn, TimeSpan? confirm = null) =>
        !IsU1 || !Features.ExcludeObject
            ? Task.FromResult(new SkipParts.Result(false, "This printer doesn't offer that."))
            : SkipParts.SkipAsync(this, name, openedOn, confirm);

    /// <summary>The phone page's buttons (it asks for a second tap before cancelling): pause, resume, cancel, light.</summary>
    public bool PhoneAction(string action)
    {
        switch (action)
        {
            case "pause" when CanPause && !Busy: PauseCommand.Execute(null); return true;
            case "resume" when CanResume && !Busy: ResumeCommand.Execute(null); return true;
            case "cancel" when CanCancel && !Busy:
                _cancelRequested = DateTime.Now;
                Run("Cancel", () => _mr.CallAsync("printer.print.cancel"));
                return true;
            case "light" when HasLight && IsOnline: LightCommand.Execute(null); return true;
            default: return false;
        }
    }

    void ConfirmCancel()
    {
        var r = Ask.Show(
            $"Cancel \"{JobTitle}\" on {Name}?\n\nThe print stops and can't be resumed.",
            "Cancel print", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;
        _cancelRequested = DateTime.Now;
        Run("Cancel", () => _mr.CallAsync("printer.print.cancel"));
    }

    async void Run(string what, Func<Task> action)
    {
        Busy = true;
        ErrorText = "";
        try { await action(); }
        catch (Exception e)
        {
            ErrorText = $"{what} failed: {PlainError.Text(e)}";
            _ = Task.Delay(10_000).ContinueWith(_ => ErrorText = "", TaskScheduler.FromCurrentSynchronizationContext());
        }
        finally { Busy = false; }
    }

    public async ValueTask DisposeAsync()
    {
        _watching = false;
        _aceTimer?.Stop();
        _cam.RemoveViewer(this);
        _cam.FrameReady -= OnFrame;
        _cam.LiveChanged -= OnLive;
        await _mr.DisposeAsync();
    }
}
