using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A print that starts by itself at a set time, and a spool drying on the bed: against a pretend U1.</summary>
public class StartLaterAndBedDryTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-later-" + Guid.NewGuid().ToString("N")[..8]);
    public StartLaterAndBedDryTests() { Directory.CreateDirectory(_dir); App.Settings.BedDries.Clear(); App.Settings.ActiveRuns.Clear(); }
    public void Dispose() { App.Settings.BedDries.Clear(); App.Settings.ActiveRuns.Clear(); try { Directory.Delete(_dir, true); } catch { } }

    static readonly DateTime Noon = new(2026, 12, 28, 12, 0, 0);

    [Fact]
    public void It_starts_on_time_or_not_at_all()
    {
        Assert.Equal(StartNow.Wait, StartLater.Judge(Noon, Noon.AddSeconds(-1), true, true));
        Assert.Equal(StartNow.Start, StartLater.Judge(Noon, Noon, true, true));
        Assert.Equal(StartNow.Busy, StartLater.Judge(Noon, Noon, true, false));
        Assert.Equal(StartNow.Wait, StartLater.Judge(Noon, Noon.AddMinutes(10), false, false));   // offline: it may come back
        Assert.Equal(StartNow.Start, StartLater.Judge(Noon, Noon.AddMinutes(29), true, true));
        Assert.Equal(StartNow.Missed, StartLater.Judge(Noon, Noon.AddMinutes(31), true, true));    // the PC slept: not hours later
    }

    [Fact]
    public void Times_are_later_today_and_read_plainly()
    {
        var t = StartLater.Times(Noon, Noon);
        Assert.Equal((Noon.AddMinutes(30), 23), (t[0], t.Count));
        Assert.Equal(48, StartLater.Times(Noon.AddDays(1), Noon).Count);
        Assert.Equal("11:30 PM", StartLater.Say(Noon.Date.AddHours(23.5), Noon));
        Assert.Equal("tomorrow 6:00 AM", StartLater.Say(Noon.Date.AddHours(30), Noon));
        Assert.NotNull(StartLater.Problem(Noon, Noon));
        Assert.NotNull(StartLater.Problem(Noon.AddDays(8), Noon));
        Assert.Null(StartLater.Problem(Noon.AddHours(1), Noon));
    }

    async Task<(PlateRuns Runs, string Folder)> QueuedAsync(PrinterViewModel p)
    {
        var g = Path.Combine(_dir, "a.gcode");
        File.WriteAllText(g, "G28\nT0\nG1 X1\n; CONFIG_BLOCK_START\n; printer_settings_id = U1 (0.4 nozzle)\n; print_settings_id = 0.20 Standard\n; CONFIG_BLOCK_END\n");
        var project = ProjectStore.CreateFromPlates(Path.Combine(_dir, "lib"), "Bunny", PlateImporter.Read([g]), [], "");
        var runs = new PlateRuns(new ObservableCollection<PrinterViewModel> { p });
        runs.Enqueue(project, 0, p.Name, null);
        await Task.Yield();
        return (runs, Path.GetFileName(project.Folder));
    }

    [Fact]
    public async Task A_timed_plate_starts_by_itself_once()
    {
        using var u1 = new PretendU1();
        var p = await u1.ConnectAsync();
        try
        {
            var (runs, folder) = await QueuedAsync(p);
            var at = DateTime.Now.AddHours(1);
            runs.SetStart(folder, 0, at);
            Assert.StartsWith("Starts ", p.NextUpText);
            Assert.Contains("Keep the bed clear", p.NextUpText);
            Assert.Equal(at, runs.Snapshot()[0].StartAt);
            await runs.StartTimedAsync(at.AddSeconds(-5));
            Assert.Null(u1.Printing);
            await runs.StartTimedAsync(at.AddSeconds(5));
            Assert.NotNull(u1.Printing);
            Assert.Equal(("printing", null), (runs.Snapshot()[0].Status, runs.Snapshot()[0].StartAt));
            u1.Printing = null;
            await runs.StartTimedAsync(at.AddSeconds(20));
            Assert.Null(u1.Printing);
        }
        finally { await p.Moonraker.DisposeAsync(); }
    }

    [Fact]
    public async Task It_stays_in_the_queue_when_the_bed_may_not_be_clear_or_the_time_has_gone()
    {
        using var u1 = new PretendU1();
        var p = await u1.ConnectAsync();
        try
        {
            var (runs, folder) = await QueuedAsync(p);
            var at = DateTime.Now.AddHours(1);
            // Hours late.
            runs.SetStart(folder, 0, at);
            await runs.StartTimedAsync(at.AddHours(2));
            Assert.Null(u1.Printing);
            Assert.Null(runs.Snapshot()[0].StartAt);
            // Something else printed first.
            runs.SetStart(folder, 0, at);
            p.Obj("print_stats")!["state"] = "printing";
            p.RefreshForTests();
            for (var i = 0; i < 50 && runs.Snapshot()[0].StartAt != null; i++) await Task.Delay(20);
            Assert.Null(runs.Snapshot()[0].StartAt);
            Assert.Equal("queued", runs.Snapshot()[0].Status);
            // And no time can be set while it prints.
            Assert.Contains("isn't free", Assert.Throws<InvalidOperationException>(() => runs.SetStart(folder, 0, at)).Message);
        }
        finally { await p.Moonraker.DisposeAsync(); }
    }

    [Fact]
    public async Task A_timed_plate_is_first_everywhere_and_nothing_passes_it()
    {
        using var u1 = new PretendU1();
        var p = await u1.ConnectAsync();
        try
        {
            var (runs, _) = await QueuedAsync(p);
            foreach (var name in new[] { "Cat", "Dog" })
                runs.Enqueue(ProjectStore.CreateFromPlates(Path.Combine(_dir, "lib"), name, PlateImporter.Read([Path.Combine(_dir, "a.gcode")]), [], ""), 0, p.Name, null);
            string Names() => string.Join(" ", runs.Snapshot().Select(i => i.Project));
            void Move(string name, int by) => runs.MoveInQueue(runs.Snapshot().Single(i => i.Project == name).Folder, 0, by);
            Assert.Equal("Bunny Cat Dog", Names());

            var dog = runs.Snapshot()[2].Folder;
            runs.SetStart(dog, 0, DateTime.Now.AddHours(1));   // the last one gets the time
            Assert.Equal("Dog Bunny Cat", Names());
            Assert.Contains("Dog", p.NextUpText);
            Move("Dog", +1);
            Move("Bunny", -1);
            Assert.Equal("Dog Bunny Cat", Names());
            Move("Cat", -1);                                   // the others still change places
            Assert.Equal("Dog Cat Bunny", Names());
            runs.SetStart(dog, 0, null);                       // no time any more: back to its own place
            Assert.Equal("Cat Bunny Dog", Names());
        }
        finally { await p.Moonraker.DisposeAsync(); }
    }

    static BedDry Run(int temp = 50) => new() { Printer = "U1", Temp = temp, Started = Noon, Until = Noon.AddHours(8) };

    [Fact]
    public void A_drying_bed_stops_for_a_print_the_time_the_heat_or_a_hand()
    {
        BedStep Next(double minutes, string state = "standby", double target = 50, double? chamber = 30) => BedDryer.Next(Run(), Noon.AddMinutes(minutes), state, target, chamber);
        Assert.Equal(BedStep.Keep, Next(1, target: 0));      // the printer hasn't reported it yet
        Assert.Equal(BedStep.Keep, Next(60, chamber: null));
        Assert.Equal(BedStep.Changed, Next(60, target: 0));
        Assert.Equal(BedStep.Printing, Next(60, "printing", 60));
        Assert.Equal(BedStep.TooHot, Next(60, chamber: 61));
        Assert.Equal(BedStep.Done, Next(480));
        Assert.Equal((50, 8), BedDryer.Advise("PLA"));
        Assert.Equal((60, 12), BedDryer.Advise("PETG"));
        Assert.Equal("Drying on the bed: 50° · 7 h 30 min left", BedDryer.Line(Run(), Noon.AddMinutes(30)));
    }

    [Fact]
    public async Task Drying_heats_only_the_bed_and_nothing_prints_or_moves_meanwhile()
    {
        using var u1 = new PretendU1();
        var p = await u1.ConnectAsync();
        try
        {
            var dryer = new BedDryer(new ObservableCollection<PrinterViewModel> { p });
            await Assert.ThrowsAsync<InvalidOperationException>(() => dryer.StartAsync("U1", 90, 4));
            Assert.Empty(u1.Gcode);
            await dryer.StartAsync("U1", 50, 8);
            Assert.True(p.BedDrying);
            Assert.False(p.CanStartPrint);
            p.EnqueueMove("Load", "ACE_LOAD_HEAD HEAD=0 ACE=0");
            Assert.Empty(p.Moves);
            var gcode = Path.Combine(_dir, "x.gcode");
            File.WriteAllText(gcode, "G28\n");
            Assert.Contains("drying", (await Assert.ThrowsAsync<InvalidOperationException>(() => PrintService.StartAsync(p, gcode))).Message);

            await dryer.TickAsync(DateTime.Now.AddMinutes(1));      // asked for again, or the printer turns it off
            p.Obj("heater_bed")!["target"] = 50.0;
            await dryer.TickAsync(DateTime.Now.AddMinutes(5));
            await dryer.TickAsync(DateTime.Now.AddHours(9));
            Assert.False(p.BedDrying);
            Assert.True(p.CanStartPrint);
            Assert.Equal(["TARGET=50", "TARGET=50", "TARGET=50", "TARGET=0"], u1.Gcode.Select(g => g.Replace("SET_HEATER_TEMPERATURE HEATER=heater_bed ", "")));
        }
        finally { await p.Moonraker.DisposeAsync(); }
    }

    [Fact]
    public async Task A_client_never_heats_a_bed_from_runs_left_in_its_own_settings()
    {
        using var u1 = new PretendU1();
        var p = await u1.ConnectAsync();
        var (role, key) = (App.Settings.Role, App.Settings.HubKey);
        try
        {
            App.Settings.Role = "client";
            App.Settings.HubKey = "test-key";
            App.Settings.BedDries.Add(new BedDry { Printer = "U1", Temp = 50, Started = DateTime.Now.AddMinutes(-5), Until = DateTime.Now.AddHours(2) });
            var dryer = new BedDryer(new ObservableCollection<PrinterViewModel> { p });
            await dryer.TickAsync(DateTime.Now);
            Assert.Empty(u1.Gcode);   // the server runs the drying; a client leaves the bed alone
        }
        finally
        {
            App.Settings.Role = role;
            App.Settings.HubKey = key;
            App.Settings.BedDries.Clear();
            await p.Moonraker.DisposeAsync();
        }
    }

    [Fact]
    public void The_popup_waits_for_the_bed_to_be_clear() => PrinterCardUiTests.UiHost.Run(() =>
    {
        DateTime? set = null;
        var box = StartLaterPopup.Build("U1", 3 * 3600, Noon, t => set = t);
        var panel = (StackPanel)box.Child;
        var go = panel.Children.OfType<Button>().Single();
        var clear = panel.Children.OfType<CheckBox>().Single();
        Assert.False(go.IsEnabled);
        clear.IsChecked = true;
        clear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(go.IsEnabled);
        Assert.Contains(panel.Children.OfType<TextBlock>(), t => t.Text == "Done about 3:30 PM");
        Shot(box, "start-later.png", 320, 230);
        go.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(Noon.AddMinutes(30), set);
    });

    [Fact]
    public void The_drying_window_fills_in_the_filament_and_waits_for_the_spool() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "U1", Host = "10.0.0.51" });
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject> { ["print_stats"] = new() { ["state"] = "standby" } }, ["print_stats"], null);
        p.RefreshForTests();
        var w = new DryerWindow(p, -1);
        Assert.Equal(Visibility.Collapsed, w.AcePart.Visibility);
        w.BedMaterial.SelectedItem = "PETG";
        Assert.Equal(("60 °C", "12 h"), (w.BedTemp.Text, w.BedHours.Text));
        Assert.False(w.BedGo.IsEnabled);
        w.BedReady.IsChecked = true;
        w.BedReady.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(w.BedGo.IsEnabled);
        var content = (FrameworkElement)w.Content;
        w.Content = null;
        Shot(content, "dry-bed.png", 440, 460);
        p.BedDryText = "Drying on the bed: 60° · 11 h 40 min left";
        p.RefreshForTests();   // the printer's next report
        Assert.Equal(("Stop drying", Visibility.Collapsed), ((string)w.BedGo.Content, w.BedSetup.Visibility));
        w.Close();
        Shot(new PrinterCard { DataContext = p, Width = 560 }, "card-dry.png", 580, 900);
    });

    [Fact]
    public void An_idle_printer_says_ready_in_small_letters_and_a_waiting_plate_in_big_ones() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "U1", Host = "10.0.0.51" });
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject> { ["print_stats"] = new() { ["state"] = "standby" } }, ["print_stats"], null);
        p.RefreshForTests();
        foreach (var (width, small, big) in new[] { (560, 23.0, 38.0), (420, 19.0, 26.0) })
        {
            p.SetNextUp(null, null, null);
            p.RefreshForTests();
            var card = new PrinterCard { DataContext = p, Width = width };
            for (var i = 0; i < 2; i++) { card.Measure(new Size(width, 900)); card.Arrange(new Rect(0, 0, width, 900)); card.UpdateLayout(); }
            Assert.Equal(("Ready for the next print", small), (card.HeadlineText.Text, card.HeadlineText.FontSize));
            p.SetNextUp("Next: Bunny. Clear the bed, then start it.", () => { }, () => { });
            p.RefreshForTests();
            card.UpdateLayout();
            Assert.Equal(("Clear the bed", big), (card.HeadlineText.Text, card.HeadlineText.FontSize));
        }
        p.SetNextUp(null, null, null);
        p.RefreshForTests();
        Shot(new PrinterCard { DataContext = p, Width = 560 }, "card-ready.png", 580, 700);
    });

    [Fact]
    public void A_cards_buttons_stay_in_one_row_with_two_cameras_and_a_light() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "Mr. Orange", Host = "10.0.0.51" });
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject>
        {
            ["print_stats"] = new() { ["state"] = "standby" },
            ["led cavity_led"] = (JsonObject)JsonNode.Parse("{\"color_data\":[[0.0,0.0,0.0,1.0]]}")!,
        }, ["print_stats", "led cavity_led"], null);
        typeof(PrinterViewModel).GetField("_hasUsbCamera", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(p, true);
        p.RefreshForTests();
        Assert.True(p.HasLight && p.LightOn);
        foreach (var width in new[] { 900, 625, 600, 500, 420 })
        {
            var card = new PrinterCard { DataContext = p, Width = width, FontFamily = new FontFamily("Bahnschrift") };   // as in the app
            for (var i = 0; i < 3; i++)
            {
                card.Measure(new Size(width, 900)); card.Arrange(new Rect(0, 0, width, 900)); card.UpdateLayout();
                card.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);   // the row's fit is worked out after the layout
            }
            var tops = card.HeaderButtons.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible && c.ActualWidth > 0)
                .Select(c => Math.Round((c.TranslatePoint(new Point(0, c.ActualHeight / 2), card.HeaderButtons).Y) / 6)).Distinct().ToList();
            Assert.Equal(7, card.HeaderButtons.Children.OfType<FrameworkElement>().Count(c => c.Visibility == Visibility.Visible));
            Assert.Single(tops);
            Assert.Equal(width >= 600 ? Dock.Right : Dock.Bottom, DockPanel.GetDock(card.HeaderButtons));
            Shot(card, $"card-row-{width}.png", width + 10, 330);
        }
    });

    static void Shot(FrameworkElement e, string name, int w, int h)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } shots) return;
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = e };
        System.Windows.Documents.TextElement.SetForeground(host, Brushes.White);   // a window's text color
        for (var i = 0; i < 2; i++) { host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout(); }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var s = File.Create(Path.Combine(shots, name));
        enc.Save(s);
    }

    /// <summary>Moonraker on an idle U1: takes files, starts prints and notes the bed's G-code. No printer behind it.</summary>
    sealed class PretendU1 : IDisposable
    {
        public volatile string? Printing;
        readonly ConcurrentQueue<string> _gcode = new();
        public List<string> Gcode => _gcode.Where(g => g.Contains("heater_bed")).ToList();
        readonly HttpListener _listener = new();
        readonly int _port;

        public PretendU1()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            _port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
            _listener.Start();
            _ = Task.Run(LoopAsync);
        }

        public async Task<PrinterViewModel> ConnectAsync()
        {
            var p = new PrinterViewModel(new PrinterConfig { Name = "U1", Host = "127.0.0.1", MoonrakerPort = _port });
            p.Moonraker.Start();
            for (var i = 0; i < 200 && !p.IsOnline; i++) await Task.Delay(50);
            Assert.True(p.IsOnline, "the pretend U1 didn't come online");
            p.RefreshForTests();
            return p;
        }

        async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); } catch { return; }
                if (ctx.Request.IsWebSocketRequest) { _ = HandleAsync((await ctx.AcceptWebSocketAsync(null)).WebSocket); continue; }
                await ctx.Request.InputStream.CopyToAsync(Stream.Null);
                ctx.Response.StatusCode = ctx.Request.Url!.AbsolutePath == "/server/files/upload" ? 201 : 404;
                ctx.Response.Close();
            }
        }

        async Task HandleAsync(WebSocket ws)
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    using var ms = new MemoryStream();
                    WebSocketReceiveResult r;
                    do { r = await ws.ReceiveAsync(buffer, default); ms.Write(buffer, 0, r.Count); } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    var req = JsonNode.Parse(ms.ToArray())!;
                    var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = req["id"]!.DeepClone(), ["result"] = Answer(req["method"]!.ToString(), req["params"] as JsonObject) };
                    await ws.SendAsync(Encoding.UTF8.GetBytes(reply.ToJsonString()), WebSocketMessageType.Text, true, default);
                }
            }
            catch { /* the test closes the socket */ }
        }

        JsonNode? Answer(string method, JsonObject? a)
        {
            switch (method)
            {
                case "server.info": return new JsonObject { ["klippy_state"] = "ready" };
                case "printer.objects.list": return new JsonObject { ["objects"] = new JsonArray("print_stats", "heater_bed", "temperature_sensor cavity") };
                case "printer.objects.subscribe":
                    return new JsonObject { ["status"] = new JsonObject
                    {
                        ["print_stats"] = new JsonObject { ["state"] = "standby", ["filename"] = "" },
                        ["heater_bed"] = new JsonObject { ["temperature"] = 21.0, ["target"] = 0.0 },
                        ["temperature_sensor cavity"] = new JsonObject { ["temperature"] = 22.0 },
                    } };
                case "printer.gcode.script": _gcode.Enqueue(a!["script"]!.ToString()); return "ok";
                case "printer.print.start": Printing = a!["filename"]!.ToString(); return "ok";
                default: return new JsonObject();
            }
        }

        public void Dispose() { try { _listener.Stop(); _listener.Close(); } catch { } }
    }
}
