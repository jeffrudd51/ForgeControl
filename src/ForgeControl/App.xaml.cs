using System.Diagnostics;
using System.IO;
using System.Windows;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;

namespace ForgeControl;

public partial class App : Application
{
    static App() => Services.Numbers.Pin();

    static string Suffix => AppSettings.Profile is { } p ? "." + p : "";
    static string InstanceMutex => @"Local\ForgeControl.Instance" + Suffix;
    static string ShowEvent => @"Local\ForgeControl.Show" + Suffix;

    readonly System.Collections.ObjectModel.ObservableCollection<PrinterViewModel> _printers = new();
    Mutex? _mutex;
    EventWaitHandle? _showSignal;
    TrayIcon? _tray;
    Notifier? _notifier;
    MainWindow? _main;
    bool _exiting;

    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Running when this PC is the hub.</summary>
    public static HubServer? Hub { get; private set; }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    /// <summary>The role changed in Settings (or at start): run or stop the hub. A hub keeps the PC from sleeping.</summary>
    public static async Task ApplyRoleAsync()
    {
        const uint Continuous = 0x80000000, SystemRequired = 0x1;
        SetThreadExecutionState(Settings.IsHub ? Continuous | SystemRequired : Continuous);
        // The server runs on the server, and for two weeks on a PC the server moved away from (to send clients on).
        var serve = Settings.IsHub || ServerMove.Forwarding(Settings);
        if (serve && Hub == null)
        {
            Hub = new HubServer(Settings);
            await Hub.StartAsync();
        }
        else if (!serve && Hub != null)
        {
            var h = Hub;
            Hub = null;
            await h.DisposeAsync();
        }
        if (Settings.IsHub) ProfileHub.Start(); else ProfileHub.Stop();
        ProfileClient.Start();
        RoleChanged?.Invoke();
    }

    public static event Action? RoleChanged;

    /// <summary>A short note from the tray icon (no window).</summary>
    public static void Notify(string title, string text) =>
        Current?.Dispatcher.BeginInvoke(() => (Current as App)?._tray?.Balloon(title, text));

    /// <summary>Gallery prints: single plates and plate pools.</summary>
    public static PlateRuns Runs { get; private set; } = null!;
    public static BedDryer BedDry { get; private set; } = null!;
    /// <summary>Tracked spools (kept on the server; a client asks the server for them).</summary>
    public static SpoolBook Spools { get; private set; } = null!;
    /// <summary>Each ACE's humidity over time (kept on the server).</summary>
    public static HumidityLog Humidity { get; private set; } = null!;
    public static PrintJournal Journal { get; private set; } = null!;
    public static PrinterCare Care { get; private set; } = null!;

    /// <summary>Set by the installer to ask a running copy to quit (update / uninstall).</summary>
    public static string ExitEventName => @"Local\ForgeControl.Exit" + Suffix;
    EventWaitHandle? _exitSignal;

    /// <summary>Another copy holds the single-copy lock (the handle is closed straight away, so it never keeps the lock alive).</summary>
    static bool CopyRunning()
    {
        if (!Mutex.TryOpenExisting(InstanceMutex, out var m)) return false;
        m.Dispose();
        return true;
    }

    /// <summary>The update window's work: close the running copy, install over it, start it again.</summary>
    async Task FinishUpdateAsync(UpdateWaitWindow wait)
    {
        void Ui(Action a) { try { wait.Dispatcher.Invoke(a); } catch { /* the window has gone */ } }
        Exception? failed = null;
        try
        {
            await Task.Run(() =>
            {
                // The quit request can't be taken back, so never give up while the old copy is still closing
                // (the slicer may be asking about unsaved work): giving up there left the server with nothing running.
                Installer.CloseRunningCopy(Timeout.InfiniteTimeSpan);
                Ui(wait.SayInstalling);
                Installer.Install();
            });
        }
        catch (Exception ex) { failed = ex; }
        // Whatever happened, ForgeControl runs again afterwards (the new copy, or the old one if installing failed).
        try
        {
            if (!CopyRunning() && File.Exists(Installer.InstalledExe))
                Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("Couldn't start ForgeControl after the update", ex); }
        if (failed == null)
        {
            try { wait.Close(); } catch { }
            Shutdown();
            return;
        }
        // Said, not asked: on a server nobody may be at the screen, so a box that waits for a click would hold the
        // setup for ever. The log keeps the details.
        Log.Warn($"Update to {Installer.Version} failed", failed);
        Ui(() => wait.SayFailed(failed.Message));
        await Task.Delay(TimeSpan.FromSeconds(20));
        try { wait.Close(); } catch { }
        Shutdown();
    }

    /// <summary>
    /// --selfcheck, run by publish-release.ps1: build the main window with no printers, show it off screen, open every
    /// tab, then exit with 0. A broken binding, XAML resource or tab view fails here (exit 1), not on every PC after an
    /// update. It runs before the setup and one-copy checks, so the ship-named setup file starts the app, not the setup.
    /// </summary>
    async void SelfCheck()
    {
        try
        {
            Settings = AppSettings.Load();
            Look.Apply(Settings.Look);
            WindowHelper.DimDisabledIconButtons();
            var printers = new System.Collections.ObjectModel.ObservableCollection<PrinterViewModel>();
            // The Queue and Stats tabs use these as they open, so the check starts them as a normal start does.
            Runs = new PlateRuns(printers);
            Spools = new SpoolBook(printers);
            Humidity = new HumidityLog(printers);
            Journal = new PrintJournal(printers);
            Care = new PrinterCare(printers);
            var w = new MainWindow(printers)
            {
                // Normal, not the saved maximized state: with no saved placement it opens maximized. Opacity 0 and no
                // taskbar button keep it off the server's screen while it builds, and FitToScreen may move it back on.
                WindowStartupLocation = WindowStartupLocation.Manual, WindowState = WindowState.Normal,
                Left = -20000, Top = -20000, Width = 1280, Height = 800, ShowInTaskbar = false, ShowActivated = false,
                Opacity = 0,
            };
            MainWindow = w;
            w.Show();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            w.SelfCheckTabs();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            w.Close();
            Log.Info($"Self check: the main window and every tab opened ({Installer.Version})");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Log.Error("Self check failed: the app would not open", ex);
            try { MainWindow?.Close(); } catch { }
            Shutdown(1);
        }
    }

    /// <summary>Set by the tests that lay out real windows: the app gives its look and starts nothing.</summary>
    internal static bool LookOnly { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (LookOnly)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Look.Apply(Look.System);
            return;
        }
        if (e.Args.Contains("--selfcheck"))
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SelfCheck();
            return;
        }

        // Setup and uninstall run before anything else (no single-copy lock: they close the running copy themselves).
        // Update from the server: no window, close the running copy, install over it, start it again.
        if (Installer.IsSetup && e.Args.Contains("--update"))
        {
            base.OnStartup(e);
            Look.Apply(Look.System);
            // A window, so a wait for the old copy to close doesn't look like a failed update. OnExplicitShutdown: closing
            // that window must not end the app before the old copy is started again.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var wait = new UpdateWaitWindow();
            wait.Show();
            _ = FinishUpdateAsync(wait);
            return;
        }
        var uninstall = e.Args.Contains("--uninstall");
        if (uninstall || Installer.IsSetup)
        {
            base.OnStartup(e);
            Look.Apply(Look.System);
            InstallWindow.Run(uninstall);
            Shutdown();
            return;
        }

        // Started from inside another app's package (the Claude app, say): Windows would close this copy whenever that
        // app updates, so start again outside it. Not when a copy is already running (this launch only shows it).
        var relaunched = e.Args.Contains(PackageEscape.RelaunchedArg);
        if (relaunched) PackageEscape.Cleanup(AppSettings.Profile);
        else if (!CopyRunning() && PackageEscape.InsidePackage()
                 && PackageEscape.Relaunch(e.Args, AppSettings.Profile))
        {
            Services.Log.Info("Started inside another app's package: starting again outside it");
            Shutdown();
            return;
        }

        // One copy only: a second launch (Start menu, toast click, startup) just brings the first one forward.
        _mutex = new Mutex(true, InstanceMutex, out var first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEvent).Set(); } catch { }
            Shutdown();
            return;
        }
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
        new Thread(() =>
        {
            while (_showSignal.WaitOne()) Dispatcher.BeginInvoke(() => ShowMain());
        }) { IsBackground = true, Name = "ShowSignal" }.Start();
        // The installer (update / uninstall) asks this copy to quit.
        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        new Thread(() =>
        {
            if (_exitSignal.WaitOne()) Dispatcher.BeginInvoke(() => ExitApp("closed by the installer (update or uninstall)", installer: true));
        }) { IsBackground = true, Name = "ExitSignal" }.Start();

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, ex) =>
        {
            Services.Log.Error("Unexpected error", ex.Exception);
            Ask.Show($"{ex.Exception.Message}\n\nThe details are in the log: ⚙ Settings → Diagnostics → Open log.",
                            "Something went wrong", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Services.Log.Error("Crash", ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) => { Services.Log.Warn("Background task failed", ex.Exception.GetBaseException()); ex.SetObserved(); };

        // Our own look over the Fluent theme: dark, light, or as Windows is set.
        Settings = AppSettings.Load();
        Look.Apply(Settings.Look);
        WindowHelper.KeepWindowsOnScreen();
        WindowHelper.DimDisabledIconButtons();
        System.Windows.Forms.Application.SetColorMode(Look.IsDark ? System.Windows.Forms.SystemColorMode.Dark : System.Windows.Forms.SystemColorMode.Classic);

        UpdateWait.ClearWaiting();   // a status left behind if a copy stopped while waiting for the slicer
        Services.Log.Info($"ForgeControl {Installer.Version} started as {Settings.ProductName} on {Environment.MachineName}" +
                          $" ({Settings.Printers.Count} printer{(Settings.Printers.Count == 1 ? "" : "s")}" +
                          (Settings.IsClient ? $", server {Settings.HubName} at {Settings.HubAddress}" : Settings.IsHub ? $", {Settings.Clients.Count} paired PCs" : "") + ")");
        Staging.CleanupOld();
        Priority.RaiseOwn();
        UiWatch.Start(Dispatcher);
        Reslicer.CleanupOld();
        Slicers.ImportForcaOnce();   // your Forca presets, copied into our slicer's folder the first time only
        // Before the slicer starts, so it loads them (a tenth of a second).
        if (!Settings.IsClient) U1Printers.Ensure(Settings.Printers);   // a printer preset for each U1 (a client gets its server's)
        U1Tuning.ApplyOnce();     // U1 printer presets: only the toolheads used get ready, resonance avoidance on
        ForgePresets.AddOnce();   // our print presets: 0.28 Draft, 0.20 Standard, 0.16 Quality, 0.12 Fine
        if (AppSettings.Profile == null) AppIdentity.Register();   // test copies leave the Start menu alone
        if (AppSettings.Profile == null) StartupRegistration.Refresh();
        Notifier.CleanupOldSnapshots();

        _notifier = new Notifier(Settings);
        _notifier.Activated += OnNotificationClicked;

        // First run: the setup guide (hub / client / standalone, Projects folder, printers, the slicer, Claude…).
        var firstRun = Settings.Printers.Count == 0 && !Settings.SetupDone;
        if (firstRun && !FirstRunWindow.Run()) { Shutdown(); return; }
        if (firstRun && !Settings.IsClient) U1Printers.Ensure(Settings.Printers);

        _ = ApplyRoleAsync();
        foreach (var p in Settings.Printers) _printers.Add(CreatePrinter(p));
        StartPendingSync();
        UpdateFeed.Start();
        DownloadWatcher.Apply(Settings);
        FixPlateToolsOnce();
        RoleChanged += StartPendingSync;
        PlateImporter.CleanupTemp();
        Runs = new PlateRuns(_printers);
        BedDry = new BedDryer(_printers);
        Spools = new SpoolBook(_printers);
        Humidity = new HumidityLog(_printers);
        Journal = new PrintJournal(_printers);
        Care = new PrinterCare(_printers);
        BackupRunner.Start();   // daily or weekly Library backups, when Settings says so
        // The Queue tab's count: this PC's queue (a client takes the server's from its status).
        Runs.Changed += _ => { if (!Settings.IsClient) SetQueueCount(Runs.TotalWaiting); };
        Calibration.Changed += () => _ = WaitingTests.ShareAsync();   // a paired PC tells the server what it printed or saved
        FilamentColors.Changed += () => _ = FilamentColors.ShareAsync();
        FilamentColors.TellSlicer();
        if (!Settings.IsClient) SetQueueCount(Runs.TotalWaiting);
        // Before 0.1.0-alpha.43 the Slicer tab queued a client's plates in its own Library, where nothing shows or starts
        // them. Say so once a start, so they can be added again (they now go to the server).
        else if (Runs.TotalWaiting is > 0 and var stuck)
        {
            Services.Log.Info($"{stuck} plate(s) are queued on this PC only (from the Slicer tab before alpha.43)");
            Notify("Plates queued on this PC only",
                   $"{stuck} plate{(stuck == 1 ? " was" : "s were")} added to the queue from the Slicer tab before this update, so they went into this PC's own " +
                   $"queue instead of {Settings.HubName ?? "the server"}'s. Print them again from the Slicer tab: they now go to the server's queue.");
        }

        // No slicer next to ForgeControl although its setup carried one (the install couldn't put it in place): put it
        // back now, before the window decides whether there's a Slicer tab. Only ever takes time when it's missing.
        if (SlicerView.SlicerExe == null && SlicerPayload.RepairIfMissing()) Slicers.Refresh();

        _main = new MainWindow(_printers);
        MainWindow = _main;
        _main.SettingsRequested += OpenSettings;
        _main.Closing += (_, ce) =>
        {
            _main.SavePlacement();
            if (_exiting || !Settings.CloseToTray)
            {
                // The slicer in the Slicer tab gets to ask about unsaved changes first.
                if (_main.CloseSlicerFirst(() => _main.Close())) { ce.Cancel = true; return; }
                if (!_exiting) Services.Log.Info("Exiting: the window was closed (\"keep running in the tray\" is off)");
                _exiting = true;
                Shutdown();
                return;
            }
            ce.Cancel = true;
            _main.Hide();
            if (!Settings.TrayTipShown)
            {
                Settings.TrayTipShown = true;
                Settings.Save();
                _tray?.ShowTip();
            }
        };

        _tray = new TrayIcon(_printers);
        _tray.OpenRequested += () => ShowMain();
        _tray.SettingsRequested += OpenSettings;
        _tray.ExitRequested += () => ExitApp("Exit from the tray icon");
        // Presets synced while the slicer is open need no "restart it" balloon: the Slicer tab reloads changed presets itself.

        var startHidden = e.Args.Contains("--tray");
        foreach (var p in _printers)
        {
            p.SetMainVisible(!startHidden);
            p.Start();
        }

        // The Slicer tab: start the slicer now, so the tab is ready when opened. Opened normally, a splash shows
        // until it is (any question it asks while starting shows over the splash); started in the tray, it starts
        // quietly.
        if (SlicerView.SlicerExe != null)
        {
            _ = StartSlicerAsync(_main, startHidden, firstRun);
            return;
        }
        if (!startHidden) _main.Show();
        ShowExtras(startHidden, firstRun);
    }

    // The slicer's window can only go into the tab once the main window is on screen: until the slicer is ready, the
    // main window is shown parked far off the screen ("ghost"), out of the taskbar, then put back where it was.
    bool _ghost;
    (double Left, double Top, WindowState State) _ghostPlace;

    void GhostShow(MainWindow main)
    {
        new System.Windows.Interop.WindowInteropHelper(main).EnsureHandle();   // fits it to the screen first
        _ghostPlace = (main.Left, main.Top, main.WindowState);
        main.WindowState = WindowState.Normal;
        (main.Left, main.Top) = (-32000, -32000);
        main.ShowActivated = false;
        main.ShowInTaskbar = false;
        _ghost = true;
        main.Show();
    }

    /// <summary>The ghost main window goes back where it was (it stays shown or hidden as it is).</summary>
    void Unghost()
    {
        if (!_ghost || _main == null) return;
        _ghost = false;
        (_main.Left, _main.Top) = (_ghostPlace.Left, _ghostPlace.Top);
        _main.WindowState = _ghostPlace.State;
        _main.ShowInTaskbar = true;
        _main.ShowActivated = true;
    }

    async Task StartSlicerAsync(MainWindow main, bool startHidden, bool firstRun)
    {
        if (!startHidden)
        {
            await OpenWithSplashAsync(main, firstRun);
            return;
        }
        // Started in the tray: the slicer loads quietly behind a ghost main window, which goes back to the tray after.
        var started = DateTime.Now;
        try
        {
            GhostShow(main);
            var ready = main.Slicer.PreloadAsync();
            var done = await Task.WhenAny(ready, Task.Delay(TimeSpan.FromSeconds(45)));
            Services.Log.Info(done == ready && ready.Result
                ? $"Slicer tab: ready after {(DateTime.Now - started).TotalSeconds:0.0} s"
                : "Slicer tab: not ready in time, going on without waiting");
        }
        catch (Exception ex) { Services.Log.Warn("Slicer tab: starting it failed", ex); }
        finally
        {
            if (_ghost) main.Hide();   // not opened meanwhile: back to the tray
            Unghost();
            ShowExtras(!main.IsVisible, firstRun);
        }
    }

    /// <summary>
    /// Opened normally: the splash shows while the main window gets ready (about a second), then ForgeControl opens
    /// on Printers straight away. The slicer goes on loading inside the Slicer tab, so nobody waits for it.
    /// </summary>
    async Task OpenWithSplashAsync(MainWindow main, bool firstRun)
    {
        var shownAt = DateTime.Now;
        var splash = new SplashWindow { Topmost = true };   // stays in front while the main window opens behind it
        splash.Show();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);   // let it paint first
        try
        {
            var rendered = new TaskCompletionSource();
            main.ContentRendered += (_, _) => rendered.TrySetResult();
            ShowMain();
            _ = PreloadSlicerAsync(main, shownAt);
            await Task.WhenAny(rendered.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            // Long enough to see, never a flicker
            var left = TimeSpan.FromSeconds(0.9) - (DateTime.Now - shownAt);
            if (left > TimeSpan.Zero) await Task.Delay(left);
        }
        catch (Exception ex) { Services.Log.Warn("Opening the main window failed", ex); ShowMain(); }
        finally
        {
            splash.Close();
            main.Activate();
            Services.Log.Info($"Opened after {(DateTime.Now - shownAt).TotalSeconds:0.0} s");
            ShowExtras(false, firstRun);
        }
    }

    static async Task PreloadSlicerAsync(MainWindow main, DateTime started)
    {
        try
        {
            Services.Log.Info(await main.Slicer.PreloadAsync()
                ? $"Slicer tab: ready after {(DateTime.Now - started).TotalSeconds:0.0} s"
                : "Slicer tab: the slicer didn't start");
        }
        catch (Exception ex) { Services.Log.Warn("Slicer tab: starting it failed", ex); }
    }

    /// <summary>The slicer asks something while ForgeControl is out of sight: show the window (on the Slicer tab if <paramref name="tab"/>).</summary>
    public void ShowSlicer(bool tab)
    {
        ShowMain();
        if (tab) _main?.ShowSlicerTab();
    }

    /// <summary>What opens once the main window is on screen (after the splash, or when first opened from the tray).</summary>
    void ShowExtras(bool startHidden, bool firstRun)
    {
        var main = _main!;
        void WhenShown(Action a)
        {
            if (main.IsVisible) { Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background); return; }
            void OnShown(object? s, DependencyPropertyChangedEventArgs ev)
            {
                if (!main.IsVisible) return;
                main.IsVisibleChanged -= OnShown;
                Dispatcher.BeginInvoke(a, System.Windows.Threading.DispatcherPriority.Background);
            }
            main.IsVisibleChanged += OnShown;
        }

        // After an update: What's new.
        WhenShown(() => WhatsNewWindow.ShowIfUpdated(main, firstRun));

        // A hub just set up: open its window so other PCs can be paired straight away.
        if (firstRun && Settings.IsHub)
        {
            if (startHidden) Dispatcher.BeginInvoke(() => HubWindow.Open(main), System.Windows.Threading.DispatcherPriority.Background);
            else WhenShown(() => HubWindow.Open(main));
        }
        // No Gallery folder yet (not on a client: its Gallery is the hub's).
        // (Not ApplicationIdle: with live video the app is never idle.)
        else if (!startHidden && !Settings.IsClient && string.IsNullOrEmpty(Settings.ProjectsFolder))
            WhenShown(() => ProjectsFolderWindow.Ask(main));
    }

    PrinterViewModel CreatePrinter(PrinterConfig p)
    {
        var vm = new PrinterViewModel(p);
        vm.Alert += a =>
        {
            _ = _notifier!.ShowAsync(a, silent: !PopsUpHere(a));
            _ = PhoneAlerts.SendAsync(a, Settings);   // only the server or a single PC sends these
        };
        // The server (or a single PC) looks, once per print; its alert goes to the phones too.
        vm.FirstLayerDone += (p, file) => { if (!Settings.IsClient && Journal != null) _ = FirstLayerCheck.RunAsync(p, file, Settings.Notifications, Journal); };
        vm.SaveRequested += OpenSave;
        vm.RemoteSaveRequested += (p, job) => { ShowMain(); RemoteSaveWindow.Open(_main!, p, job); };
        return vm;
    }

    /// <summary>
    /// "Finished" pops up only on the PC that sent the print; the others get a quiet copy in the notification
    /// center (and the banner on the printer card). Prints started from the slicer or the printer's screen pop up on the
    /// server. Failures, pauses and problems pop up everywhere.
    /// </summary>
    static bool PopsUpHere(PrinterAlert a)
    {
        var ended = a.Kind is AlertKind.Finished or AlertKind.PlateDone or AlertKind.Failed or AlertKind.Cancelled;
        var finished = a.Kind is AlertKind.Finished or AlertKind.PlateDone;
        if (Settings.IsClient)
        {
            bool mine;
            lock (HubClient.SentByMe)
            {
                mine = HubClient.SentByMe.ContainsKey(a.Printer.Name);
                if (ended) HubClient.SentByMe.Remove(a.Printer.Name);
            }
            if (!finished || mine) return true;
            // Not sent from here: pop up only if the app didn't start it and this PC was picked for that printer.
            var st = HubClient.LastStatus?.Printers.FirstOrDefault(p => p.Name == a.Printer.Name);
            return st is { Origin: null } && string.Equals(st.PopsUpOn, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        }
        if (Settings.IsHub)
        {
            var origin = JobOrigins.Get(a.Printer.Name);
            if (ended) JobOrigins.Clear(a.Printer.Name);
            if (!finished) return true;
            return (origin ?? JobOrigins.PopupPc(a.Printer.Name)) == JobOrigins.Server;
        }
        return true;
    }

    // ---- client: finished prints waiting on the server ----------------------------------------
    static System.Windows.Threading.DispatcherTimer? _pendingTimer;

    /// <summary>Client: ask the server for prints waiting for Save / Don't save every 15 s (and right after changes).</summary>
    /// <summary>Once, on the PC that keeps the Gallery: plates imported before 0.9.31 get the toolheads their gcode uses.</summary>
    void FixPlateToolsOnce()
    {
        if (Settings.IsClient || Settings.PlateToolsChecked || Settings.ProjectsFolder is not { Length: > 0 } root) return;
        Task.Run(() =>
        {
            foreach (var p in ProjectStore.List(root))
                foreach (var what in ProjectStore.FixPlateTools(p))
                    Services.Log.Info($"Library: {p.Title}, {what}: now the toolheads its gcode prints with");
        }).ContinueWith(t =>
        {
            if (t.IsFaulted) { Services.Log.Warn("Couldn't check the Library's toolheads", t.Exception?.GetBaseException()); return; }
            Settings.PlateToolsChecked = true;
            Settings.Save();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void StartPendingSync()
    {
        _pendingTimer?.Stop();
        if (!Settings.IsClient)
        {
            foreach (var p in _printers) p.SetRemotePending(null);
            SetUpdate(null);
            _ = UpdateFeed.CheckIfDueAsync();   // not a client (any more): updates come from GitHub, once a day
            return;
        }
        _pendingTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _pendingTimer.Tick += async (_, _) => await SyncPendingAsync();
        _pendingTimer.Start();
        _ = SyncPendingAsync();
    }

    bool _serverDown;
    /// <summary>Client: when the server last answered, and why it didn't the last time it didn't (for Diagnostics).</summary>
    public static DateTime? LastServerContact { get; private set; }
    public static string LastServerError { get; private set; } = "";

    async Task SyncPendingAsync()
    {
        if (!Settings.IsClient) return;
        HubStatus status;
        try
        {
            status = await HubClient.StatusAsync();
            if (LastServerContact == null || _serverDown) { _ = WaitingTests.ShareAsync(); _ = FilamentColors.ShareAsync(); _ = ToolheadAlign.ShareAsync(); }
            if (_serverDown) { Services.Log.Info($"Client: {Settings.HubName} reachable again"); _serverDown = false; }
            LastServerContact = DateTime.Now;
            LastServerError = "";
        }
        catch (Exception e)
        {
            // Server unreachable: keep what's shown, log it once per outage.
            if (!_serverDown) Services.Log.Warn($"Client: can't reach {Settings.HubName} at {Settings.HubAddress}", e);
            _serverDown = true;
            LastServerError = e.Message;
            return;
        }
        SetUpdate(HubClient.IsNewer(status.Version, Installer.Version) ? status.Version : null);
        AutoUpdateClient();
        foreach (var p in _printers)
        {
            p.SetRemotePending(status.Pending.Where(j => j.Printer == p.Name).OrderByDescending(j => j.Ended ?? j.Started).FirstOrDefault());
            // Keep / Don't keep: the same ask as the server's card (none from an older server: nothing shown, no error).
            if (status.AskFor(p.Name) is not { } ask) { if (p.HasKeepAsk) p.SetKeepAsk(null, null, null); }
            else if (!p.HasKeepAsk || p.KeepText != ask.Text)
            {
                var item = ask;
                p.SetKeepAsk(item.Text, () => _ = AnswerKeepAsync(p, item, keep: true), () => _ = AnswerKeepAsync(p, item, keep: false));
            }
            p.BedDryText = status.Printers.FirstOrDefault(x => x.Name == p.Name)?.BedDry ?? "";
            var next = status.Printers.FirstOrDefault(x => x.Name == p.Name)?.NextUp;
            if (next == null) { if (p.HasNextUp) p.SetNextUp(null, null, null); continue; }
            if (p.NextUpText == next) continue;
            var printer = p;
            p.SetNextUp(next, () => _ = RemoteStartNextAsync(printer), () => (MainWindow as MainWindow)?.ShowQueue());
        }
        SetQueueCount(status.Queued);
        await SyncPrinterNamesAsync(false);
    }

    /// <summary>Plates waiting in the queue (this PC's, or the server's on a client): the Queue tab's count.</summary>
    public static int QueueCount { get; private set; }
    public static event Action? QueueChanged;

    static void SetQueueCount(int n)
    {
        if (n == QueueCount) return;
        QueueCount = n;
        QueueChanged?.Invoke();
    }

    /// <summary>Client: "Bed is clear, start next" on a printer card; the server starts the plate.</summary>
    async Task RemoteStartNextAsync(PrinterViewModel p)
    {
        if (!p.CanStartPrint)
        {
            p.RaiseAlert(AlertKind.Problem, $"{p.Name}: couldn't start the next plate", $"{p.Name} isn't ready (it's {p.StatusText.ToLowerInvariant()}).");
            return;
        }
        p.SetNextUp($"Asking {Settings.HubName ?? "the server"} to start the next plate…", null, null);
        try
        {
            var r = await HubClient.StartNextAsync(p.Name);
            lock (HubClient.SentByMe) HubClient.SentByMe[p.Name] = r.RemoteFile;
        }
        catch (Exception e)
        {
            p.RaiseAlert(AlertKind.Problem, $"{p.Name}: couldn't start the next plate", Services.PlainError.Text(e));
            p.SetNextUp(null, null, null);   // the next sync puts it back if plates still wait
        }
        SyncPendingSoon();
    }

    /// <summary>Client: Keep / Don't keep on a printer card. The server answers; the next sync clears it here and on the server's card.</summary>
    async Task AnswerKeepAsync(PrinterViewModel p, KeepItem ask, bool keep)
    {
        try { await HubClient.AnswerKeepAsync(ask.Folder, ask.Plate, keep); }
        catch (Exception e) { Services.Log.Warn($"{p.Name}: couldn't answer Keep for {ask.Folder}", e); }
        p.SetKeepAsk(null, null, null);
        SyncPendingSoon();
    }

    // ---- updates: a client from its server, everyone else from GitHub -------------------------

    /// <summary>A newer version to update to (the server's on a client, GitHub's otherwise), or null.</summary>
    public static string? UpdateVersion { get; private set; }
    public static event Action? UpdateChanged;

    static void SetUpdate(string? version)
    {
        if (version == UpdateVersion) return;
        UpdateVersion = version;
        UpdateChanged?.Invoke();
    }

    static string? _autoTried;

    /// <summary>
    /// A client follows its server: when the server runs a newer version, the client installs it by itself (it restarts
    /// in a few seconds) once nothing is open but the main window, so a print, slot or settings window is never cut off.
    /// One try per version; if it fails, the update stays offered at the top right.
    /// </summary>
    void AutoUpdateClient()
    {
        if (!Settings.IsClient || UpdateVersion is not { } v || _autoTried == v) return;
        if (Windows.OfType<Window>().Any(w => w != MainWindow && w.IsVisible && w is not (Views.AlertPopup or Views.CameraWindow))) return;
        _autoTried = v;
        Services.Log.Info($"Client: {Settings.HubName} runs {v}, updating by itself in {AutoUpdateDelay.TotalSeconds:0} s");

        // A heads-up first: a window with a countdown, Update now and Not now (which leaves it offered at the top right).
        Views.UpdateNoticeWindow.Show(v, (int)AutoUpdateDelay.TotalSeconds,
            now: () =>
            {
                Services.Log.Info($"Client: updating to {v}");
                _ = UpdateAsync().ContinueWith(t => { if (t.IsFaulted) Services.Log.Warn($"Client: automatic update to {v} failed; it stays offered", t.Exception); });
            },
            later: () => Services.Log.Info($"Client: update to {v} put off (Not now); it stays offered"));
    }

    static readonly TimeSpan AutoUpdateDelay = TimeSpan.FromSeconds(30);

    /// <summary>GitHub has a newer release (or none: null).</summary>
    public static void OfferUpdate(string? version) => SetUpdate(version);

    /// <summary>Downloads the update and runs it as a quiet update: this copy closes, the new one starts.</summary>
    public static async Task UpdateAsync(IProgress<double>? progress = null)
    {
        if (UpdateVersion is not { } v) return;
        Services.Log.Info($"Updating to {v} from {(Settings.IsClient ? Settings.HubName : "GitHub")}");
        string setup;
        try { setup = Settings.IsClient ? await HubClient.DownloadUpdateAsync(v, progress) : await UpdateFeed.DownloadAsync(progress); }
        catch (Exception e) { Services.Log.Warn($"Update to {v} failed", e); throw; }
        Process.Start(new ProcessStartInfo(setup) { ArgumentList = { "--update" }, UseShellExecute = false });
    }
    /// <summary>Something changed (saved, dismissed, a print ended): refresh the banners shortly.</summary>
    public static void SyncPendingSoon()
    {
        if (Current is not App app || !Settings.IsClient) return;
        app._namesChecked = DateTime.MinValue;
        app.Dispatcher.BeginInvoke(async () => { await Task.Delay(1500); await app.SyncPendingAsync(); });
    }

    /// <summary>Printers edited in Settings: keep unchanged ones running, start new ones, stop removed ones.</summary>
    public async void ApplyPrinters(List<PrinterConfig> configs)
    {
        // Same address and ports, new name: renamed, not a new printer.
        static bool Same(PrinterConfig a, PrinterConfig b) =>
            string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) && a.MoonrakerPort == b.MoonrakerPort && a.WebPort == b.WebPort;
        // A printer whose ports or type (U1 or Kobra) changed starts afresh: its connection and camera are made for those.
        static bool Reusable(PrinterConfig a, PrinterConfig b) => Same(a, b) && PrinterKind.Normalize(a.Kind) == PrinterKind.Normalize(b.Kind);
        var renames = new List<(string From, string To)>();
        foreach (var c in configs)
            if (_printers.FirstOrDefault(v => Same(v.Config, c)) is { } v && v.Name != c.Name && !configs.Any(o => o != c && o.Name == v.Name))
                renames.Add((v.Name, c.Name));

        Settings.Printers = configs;
        foreach (var (from, to) in renames) NoteRename(from, to);
        Settings.Save();
        if (!Settings.IsClient && U1Printers.Ensure(configs) > 0 && SlicerUserFiles.SlicerRunning())
            Notify("The slicer has a new printer", "Restart ForgeControl to see it in the Slicer tab. Everything else can use it already.");

        var keep = new List<PrinterViewModel>();
        foreach (var c in configs)
        {
            var existing = _printers.FirstOrDefault(v => v.Name == c.Name && Reusable(v.Config, c) && !keep.Contains(v))
                           ?? (renames.Any(r => r.To == c.Name) ? _printers.FirstOrDefault(v => Reusable(v.Config, c) && !keep.Contains(v)) : null);
            if (existing != null) { existing.Rename(c); keep.Add(existing); }
            else
            {
                var vm = CreatePrinter(c);
                keep.Add(vm);
                vm.SetMainVisible(_main?.IsVisible == true);
                vm.Start();
            }
        }
        var removed = _printers.Where(v => !keep.Contains(v)).ToList();
        _printers.Clear();
        foreach (var v in keep) _printers.Add(v);
        foreach (var v in removed)
        {
            try { await v.DisposeAsync(); } catch { }
        }
        if (Settings.IsClient && renames.Count > 0) SyncPendingSoon();   // tell the server
    }

    /// <summary>
    /// A printer renamed (the list itself is saved by the caller): everything kept under its name follows it — prints
    /// waiting to be saved, the queue, spools loaded in it, humidity readings, who gets its pop-ups — and history
    /// recorded under the old name shows the new one.
    /// </summary>
    static void NoteRename(string from, string to)
    {
        Services.Log.Info($"Printer renamed: {from} → {to}");
        Settings.PrinterRenames.Remove(to);
        Settings.PrinterRenames[from] = to;
        foreach (var k in Settings.PrinterRenames.Where(kv => kv.Value == from).Select(kv => kv.Key).ToList()) Settings.PrinterRenames[k] = to;
        if (Settings.PopupPc.Remove(from, out var pc)) Settings.PopupPc[to] = pc;
        if (Settings.ToolheadsAligned.Remove(from, out var aligned)) Settings.ToolheadsAligned[to] = aligned;
        if (Settings.JobOrigins.Remove(from, out var origin)) Settings.JobOrigins[to] = origin;
        lock (HubClient.SentByMe) if (HubClient.SentByMe.Remove(from, out var sent)) HubClient.SentByMe[to] = sent;
        if (Settings.IsClient) return;   // the rest lives on the server
        Staging.RenamePrinter(from, to);
        Runs?.RenamePrinter(from, to);
        BedDry?.RenamePrinter(from, to);
        Spools?.RenamePrinter(from, to);
        HumidityLog.RenamePrinter(from, to);
        Journal?.RenamePrinter(from, to);
        Care?.RenamePrinter(from, to);
    }

    /// <summary>
    /// Server: a paired PC renamed a printer (found by its address). Refuses a name another printer already has.
    /// </summary>
    public string? RenameFromClient(string host, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "A printer needs a name.";
        var c = Settings.Printers.FirstOrDefault(p => string.Equals(p.Host, host, StringComparison.OrdinalIgnoreCase));
        if (c == null) return $"The server has no printer at {host}.";
        if (c.Name == name) return null;
        if (Settings.Printers.Any(p => p != c && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            return $"The server already has a printer called {name}.";
        var list = Settings.Printers.Select(p => p == c ? Copy(p, name) : p).ToList();
        ApplyPrinters(list);
        return null;
    }

    static PrinterConfig Copy(PrinterConfig p, string name) => new()
    {
        Name = name, Host = p.Host, MoonrakerPort = p.MoonrakerPort, WebPort = p.WebPort, UsbCamera = p.UsbCamera, SmallPicture = p.SmallPicture, SmallCorner = p.SmallCorner, PhotoFolder = p.PhotoFolder,
        PlugHost = p.PlugHost,
    };

    DateTime _namesChecked = DateTime.MinValue;

    /// <summary>
    /// Client: keep printer names the same as the server's. A name changed on this PC since the two last agreed goes
    /// to the server (so every PC shows it); one changed on the server comes here.
    /// </summary>
    async Task SyncPrinterNamesAsync(bool now)
    {
        if (!now && DateTime.Now - _namesChecked < TimeSpan.FromMinutes(1)) return;
        _namesChecked = DateTime.Now;
        List<HubPrinter> theirs;
        try { theirs = await HubClient.PrintersAsync(); }
        catch { return; }
        var agreed = Settings.PrinterNamesAgreed;
        var list = Settings.Printers.ToList();
        var changed = false;
        for (var i = 0; i < list.Count; i++)
        {
            var mine = list[i];
            var server = theirs.FirstOrDefault(h => string.Equals(h.Host, mine.Host, StringComparison.OrdinalIgnoreCase));
            if (server == null) continue;
            var key = mine.Host.ToLowerInvariant();
            if (server.Name == mine.Name) { if (!agreed.TryGetValue(key, out var a) || a != mine.Name) { agreed[key] = mine.Name; Settings.Save(); } continue; }
            if (HubClient.RenamedHere(mine.Name, agreed.GetValueOrDefault(key)))
            {
                // Renamed on this PC since the two last agreed: the new name goes to the server.
                try
                {
                    var r = await HubClient.RenamePrinterAsync(mine.Host, mine.Name);
                    if (r.Ok) { agreed[key] = mine.Name; Settings.Save(); Services.Log.Info($"Client: renamed {server.Name} to {mine.Name} on {Settings.HubName}"); continue; }
                    Services.Log.Warn($"Client: {Settings.HubName} kept the name {server.Name}: {r.Message}");
                }
                catch (Exception e) { Services.Log.Warn($"Client: couldn't rename {server.Name} to {mine.Name} on {Settings.HubName}", e); continue; }
            }
            // Renamed on the server (or the server refused this one): take its name.
            list[i] = Copy(mine, server.Name);
            agreed[key] = server.Name;
            changed = true;
        }
        // Then the same printers as the server: ones added there come here, ones removed there go, same order.
        // (A server with none at all is left alone: that's a server still being set up, not "remove them all".)
        if (theirs.Count > 0)
        {
            var mirrored = HubClient.Mirror(theirs, list);
            if (!HubClient.SamePrinters(mirrored, list))
            {
                var added = mirrored.Where(m => !list.Any(c => string.Equals(c.Host, m.Host, StringComparison.OrdinalIgnoreCase))).Select(m => m.Name);
                var gone = list.Where(c => !mirrored.Any(m => string.Equals(c.Host, m.Host, StringComparison.OrdinalIgnoreCase))).Select(c => c.Name);
                Services.Log.Info($"Client: printers made the same as {Settings.HubName}'s (added: {string.Join(", ", added).Trim()}; removed: {string.Join(", ", gone).Trim()})");
                list = mirrored;
                changed = true;
            }
        }
        if (changed) ApplyPrinters(list);
    }

    /// <summary>A printer's tile dragged to another spot on the dashboard: the new order is kept.</summary>
    public void MovePrinter(PrinterViewModel printer, int to)
    {
        var from = _printers.IndexOf(printer);
        if (from < 0 || to < 0 || to >= _printers.Count || from == to) return;
        _printers.Move(from, to);
        // The saved list in the same order (matched by name and address; any not shown keep their place at the end).
        var ordered = _printers.Select(v => Settings.Printers.FirstOrDefault(c => c.Name == v.Name && c.Host == v.Host))
                               .Where(c => c != null).Select(c => c!).ToList();
        Settings.Printers = ordered.Concat(Settings.Printers.Where(c => !ordered.Contains(c))).ToList();
        Settings.Save();
        Services.Log.Info($"Printers rearranged: {string.Join(", ", _printers.Select(v => v.Name))}");
    }

    /// <summary>A Gallery card was clicked: one plate → the print window; several (or none yet) → the project window.</summary>
    public void OpenGalleryPrint(ProjectInfo project)
    {
        if (project.Plates.Count != 1) ProjectWindow.Open(_main!, project, _printers);
        else PrintProjectWindow.Open(_main!, project, 0, _printers);
    }

    /// <summary>Client: open a project from the server's Gallery (one plate → print window; several → project window).</summary>
    public void OpenRemoteProject(HubProject h)
    {
        var p = h.Project;
        p.Folder = HubClient.CacheFolder(h.Folder);
        // No plates yet (or several): the project window, which has Add plates…
        if (p.Plates.Count != 1) ProjectWindow.Open(_main!, p, _printers, h.Folder);
        else PrintProjectWindow.Open(_main!, p, 0, _printers, h.Folder);
    }

    public async void OpenRemoteProject(string folder)
    {
        try { OpenRemoteProject((await HubClient.DetailAsync(folder)).Project); }
        catch (Exception e) { Ask.Show(_main!, $"Couldn't open the project from {Settings.HubName ?? "the server"}: {Services.PlainError.Text(e)}", "Open project", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    public void OpenPlatePrint(Window owner, ProjectInfo project, int plate) =>
        PrintProjectWindow.Open(owner, project, plate, _printers);

    public System.Collections.ObjectModel.ObservableCollection<PrinterViewModel> Printers => _printers;

    void OpenSave(PrinterViewModel printer, StagedJob job)
    {
        ShowMain();
        var root = Settings.ProjectsFolder;
        if (Settings.IsClient && (string.IsNullOrEmpty(root) || !Directory.Exists(root)))
        {
            // A client keeps no Library of its own: finished prints are saved on the server, from the printer card's
            // banner, which the main window (just shown) has.
            return;
        }
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) root = ProjectsFolderWindow.Ask(_main);
        if (root == null) return;
        SaveProjectWindow.Open(_main!, printer, job, root);
    }

    void ShowMain(string? printer = null)
    {
        if (_main == null) return;
        Unghost();
        if (!_main.IsVisible) _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.Unminimize();
        _main.Activate();
        _main.Topmost = true;   // reliably come to the front from a tray / toast click
        _main.Topmost = false;
        if (printer != null) _main.ScrollTo(printer);
    }

    void OnNotificationClicked(string? printer, string action)
    {
        var vm = _printers.FirstOrDefault(p => p.Name == printer);
        if (action == "camera" && vm != null)
        {
            ShowMain(printer);
            CameraWindow.Open(vm, fullScreen: false);
        }
        else if (action == "save" && vm != null)
        {
            ShowMain(printer);
            vm.RequestSave();
        }
        else if (action == "next" && vm != null)
        {
            ShowMain(printer);
            Runs.StartNextOn(vm);
        }
        else ShowMain(printer);
    }

    void OpenSettings()
    {
        ShowMain();
        SettingsWindow.Open(_main!, Settings, _printers, _notifier!);
    }

    /// <summary>⚙ Settings on its Help page (the top bar's ? button).</summary>
    public void OpenHelp()
    {
        ShowMain();
        SettingsWindow.OpenHelp(_main!, Settings, _printers, _notifier!);
    }

    SlicerWait? _updateWait;
    System.Windows.Threading.DispatcherTimer? _updateWaitTimer;

    /// <summary>
    /// The installer asked this copy to quit while the Slicer tab has unsaved work (its title starts with '*'): wait
    /// instead of closing the slicer. The update bar says to save or close it, and the wait is checked again every
    /// 30 s (<see cref="SlicerWait.CheckInterval"/>). True when waiting; false: go on and exit now.
    /// </summary>
    bool UpdateWaitingForSlicer(string why)
    {
        _updateWait ??= new SlicerWait(
            unsaved: () => _main?.SlicerHasUnsavedWork == true,
            installerAlive: Installer.SetupRunning,
            show: () =>
            {
                UpdateWait.MarkWaiting();
                ShowSlicer(tab: true);
                _main?.ShowUpdateWaiting(true);
            },
            hide: () =>
            {
                UpdateWait.ClearWaiting();
                _main?.ShowUpdateWaiting(false);
            },
            proceed: () => ExitApp(why, installer: true),
            log: m => Services.Log.Info($"Update: {m}"));
        if (!_updateWait.Request()) return false;
        if (_updateWaitTimer == null)
        {
            _updateWaitTimer = new System.Windows.Threading.DispatcherTimer { Interval = SlicerWait.CheckInterval };
            _updateWaitTimer.Tick += (_, _) => _updateWait?.Check();
        }
        _updateWaitTimer.Start();
        return true;
    }

    void ExitApp(string why, bool installer = false)
    {
        // The slicer in the Slicer tab gets to ask about unsaved changes first. When the installer is closing this
        // copy, nobody may be at the screen to answer that question: instead, while the slicer has unsaved work (its
        // title starts with '*'), this copy waits (a line in the update bar, checked again every 30 s) and the
        // installer carries on once the work is saved or the slicer closed.
        if (_main != null)
        {
            if (installer)
            {
                if (UpdateWaitingForSlicer(why)) return;
                if (_main.CloseSlicerForInstaller(() => ExitApp(why, installer))) return;
            }
            else
            {
                if (_main.CloseSlicerFirst(() => ExitApp(why))) { ShowMain(); return; }
            }
        }
        _updateWaitTimer?.Stop();
        UpdateWait.ClearWaiting();
        Services.Log.Info($"Exiting: {why}");
        _exiting = true;
        _main?.SavePlacement();   // Exit from the tray, an update or uninstall closing this copy
        Shutdown();
    }

    // Windows signing out or shutting down: remember the window too.
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Services.Log.Info($"Exiting: Windows is {(e.ReasonSessionEnding == ReasonSessionEnding.Shutdown ? "shutting down" : "signing out")}");
        try { _main?.SavePlacement(); } catch { }
        base.OnSessionEnding(e);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _updateWaitTimer?.Stop();
        UpdateWait.ClearWaiting();
        _tray?.Dispose();
        _main?.ShutdownClaude();
        PhoneChat.Shutdown();
        PhoneSlicer.Shutdown();
        Spools?.Flush();
        if (Hub != null) { try { await Hub.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3)); } catch { } }
        foreach (var p in _printers)
        {
            try { await p.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        }
        _mutex?.Dispose();
        base.OnExit(e);
    }

}
