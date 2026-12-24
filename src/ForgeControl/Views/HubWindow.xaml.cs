using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>⚙ Settings → Hub and clients: standalone / hub / client, pairing, paired PCs.</summary>
public partial class HubWindow : Window
{
    static HubWindow? _open;
    readonly AppSettings _s = App.Settings;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };

    public static void Open(Window owner)
    {
        if (_open != null) { _open.Activate(); return; }
        _open = new HubWindow { Owner = owner };
        _open.Closed += (_, _) => _open = null;
        _open.Show();
    }

    HubWindow()
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        (_s.Role switch { "hub" => HubRadio, "client" => ClientRadio, _ => StandaloneRadio }).IsChecked = true;
        AddressBox.Text = _s.HubAddress ?? "";
        _tick.Tick += (_, _) => ShowCode();
        App.RoleChanged += Refresh;
        ProfileClient.Changed += OnProfilesChanged;
        Closed += (_, _) =>
        {
            App.RoleChanged -= Refresh;
            ProfileClient.Changed -= OnProfilesChanged;
            if (App.Hub != null) { App.Hub.Changed -= OnHubChanged; App.Hub.CancelCode(); }
            _tick.Stop();
        };
        Refresh();
    }

    void OnHubChanged() => Dispatcher.BeginInvoke(Refresh);
    void OnProfilesChanged() => Dispatcher.BeginInvoke(ShowProfiles);

    void ShowProfiles()
    {
        HubProfilesText.Text = $"{ProfileHub.Count} presets (printer, filament, process) from this PC's slicer are the master copy; "
            + $"paired PCs keep their slicer in step with them, and edits on any PC come back here. "
            + $"Backup and the last 10 versions of each: {ProfileHub.Root}";
        ClientProfilesText.Text = _s.IsClient ? (ProfileClient.StatusText.Length > 0 ? ProfileClient.StatusText : "Slicer presets: checking…") : "";
    }

    async void Role_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;   // the radios are set from the settings while the window opens
        var role = HubRadio.IsChecked == true ? "hub" : ClientRadio.IsChecked == true ? "client" : "standalone";
        if (role == _s.Role) { Refresh(); return; }
        if (_s.Role == "client" && !string.IsNullOrEmpty(_s.HubKey)
            && Ask.Show(this, $"Stop using {_s.HubName ?? "the server"}? This PC will need a new pairing code to connect again.",
                               "Server and clients", MessageBoxButton.OKCancel) != MessageBoxResult.OK)
        {
            ClientRadio.IsChecked = true;
            return;
        }
        if (_s.Role == "hub" && _s.Clients.Count > 0
            && Ask.Show(this, $"Stop being the server? The paired PCs ({string.Join(", ", _s.Clients.Select(c => c.Name))}) won't be able to connect until it's the server again.",
                               "Server and clients", MessageBoxButton.OKCancel) != MessageBoxResult.OK)
        {
            HubRadio.IsChecked = true;
            return;
        }
        if (_s.Role == "client") { _s.HubKey = null; _s.HubName = null; }
        _s.Role = role;
        _s.Save();
        await App.ApplyRoleAsync();
        (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
    }

    void Refresh()
    {
        HubPanel.Visibility = _s.Role == "hub" ? Visibility.Visible : Visibility.Collapsed;
        ClientPanel.Visibility = _s.Role == "client" ? Visibility.Visible : Visibility.Collapsed;

        if (App.Hub is { } hub)
        {
            hub.Changed -= OnHubChanged;
            hub.Changed += OnHubChanged;
            HubStatus.Text = hub.Error ?? (hub.Addresses.Count == 0 ? "Starting…"
                : $"Running (ForgeControl Server {Installer.Version}). Other PCs connect to {string.Join(" or ", hub.Addresses)}  (this PC: {HubServer.HubName}).\n" +
                  $"Phone page (a phone with Tailscale): http://{hub.Addresses[0]}{PhoneServer.PagePath}, paired with a code from Pair Device.");
            ClientRows.Children.Clear();
            if (_s.Clients.Count == 0)
                ClientRows.Children.Add(new TextBlock { Text = "None yet.", Foreground = (System.Windows.Media.Brush)FindResource("TextFillColorSecondaryBrush") });
            foreach (var c in _s.Clients.OrderBy(c => c.Name))
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var remove = new Button { Content = "Remove", Padding = new Thickness(12, 3, 12, 3) };
                DockPanel.SetDock(remove, Dock.Right);
                remove.Click += (_, _) =>
                {
                    if (Ask.Show(this, $"Remove {c.Name}? It won't be able to connect until it's paired again.", "Server and clients",
                                        MessageBoxButton.OKCancel) == MessageBoxResult.OK) hub.Remove(c);
                };
                row.Children.Add(remove);
                row.Children.Add(new TextBlock
                {
                    Text = $"{c.Name}  ·  {(c.Version.Length > 0 ? "version " + c.Version + "  ·  " : "")}paired {c.Paired:MMM d}  ·  last seen {Ago(c.LastSeen)}",
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                });
                ClientRows.Children.Add(row);
            }
            ShowCode();
            BuildPopupRows();
        }

        var connected = _s.IsClient;
        ConnectForm.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        ConnectedPanel.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        MovePanel.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        ShowProfiles();
        ConnectedText.Text = connected ? $"Connected to {_s.HubName} ({_s.HubAddress}){(_s.HubVersion is { Length: > 0 } v ? $", ForgeControl Server {v}" : "")}. This PC: ForgeControl Client {Installer.Version}." : "";
    }

    string _popupKey = "";

    /// <summary>One row per printer: which PC gets the "finished" pop-up for prints the app didn't start.</summary>
    void BuildPopupRows()
    {
        var pcs = _s.Clients.Select(c => c.Name).OrderBy(n => n).ToList();
        var key = string.Join("|", _s.Printers.Select(p => p.Name)) + "#" + string.Join("|", pcs);
        if (key == _popupKey) return;   // the server reports often (last seen); don't redraw under the mouse
        _popupKey = key;
        PopupRows.Children.Clear();
        foreach (var printer in _s.Printers.Select(p => p.Name))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var box = new ComboBox { Width = 240 };
            System.Windows.Automation.AutomationProperties.SetName(box, $"Pop-ups for {printer}");
            DockPanel.SetDock(box, Dock.Right);
            box.Items.Add(new ComboBoxItem { Content = $"This PC ({HubServer.HubName})", Tag = JobOrigins.Server });
            foreach (var pc in pcs) box.Items.Add(new ComboBoxItem { Content = pc, Tag = pc });
            var current = JobOrigins.PopupPc(printer);
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == current) ?? box.Items[0];
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not ComboBoxItem { Tag: string pc }) return;
                if (pc == JobOrigins.Server) _s.PopupPc.Remove(printer); else _s.PopupPc[printer] = pc;
                _s.Save();
            };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = printer, VerticalAlignment = VerticalAlignment.Center });
            PopupRows.Children.Add(row);
        }
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d < TimeSpan.FromMinutes(2) ? "just now" : d < TimeSpan.FromHours(1) ? $"{(int)d.TotalMinutes} min ago"
             : t.Date == DateTime.Today ? $"today {t:HH:mm}" : $"{t:MMM d HH:mm}";
    }

    void Pair_Click(object sender, RoutedEventArgs e)
    {
        if (App.Hub == null) return;
        var code = App.Hub.NewCode();
        CodeText.Text = $"{code[..3]} {code[3..]}";
        _tick.Start();
        ShowCode();
    }

    void ShowCode()
    {
        var expires = App.Hub?.CodeExpires;
        var left = expires - DateTime.Now;
        var open = left > TimeSpan.Zero;
        CodePanel.Visibility = CodeHelp.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PairButton.Content = open ? "New code" : "Pair Device";
        if (open) CodeExpiry.Text = $"works for {left!.Value:m\\:ss}";
        else _tick.Stop();
    }

    async void Connect_Click(object sender, RoutedEventArgs e)
    {
        var address = AddressBox.Text.Trim();
        var code = new string(CodeBox.Text.Where(char.IsDigit).ToArray());
        if (address.Length == 0) { ClientStatus.Text = "Type the server PC's address."; return; }
        if (code.Length != 6) { ClientStatus.Text = "The code is 6 digits."; return; }
        ConnectButton.IsEnabled = false;
        ClientStatus.Text = "Connecting…";
        try
        {
            var hello = await HubClient.HelloAsync(address);
            var reply = await HubClient.PairAsync(address, code, Environment.MachineName);
            _s.HubAddress = address;
            _s.HubName = reply.Hub;
            _s.HubKey = reply.Key;
            _s.HubVersion = hello.Version;
            _s.Role = "client";
            _s.Save();
            CodeBox.Text = "";
            await TakeHubPrinters(hello.Hub);
            ClientStatus.Text = $"Paired with {hello.Hub}. The Library now comes from there.";
            await App.ApplyRoleAsync();
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
        }
        catch (HubClient.HubException ex) { ClientStatus.Text = ex.Message; }
        catch (Exception ex) { ClientStatus.Text = "Couldn't connect: " + PlainError.Text(ex); }
        finally { ConnectButton.IsEnabled = true; }
    }

    /// <summary>After pairing: watch the same printers as the hub (a client always shows the server's printers).</summary>
    async Task TakeHubPrinters(string hub)
    {
        try
        {
            var theirs = await HubClient.PrintersAsync();
            if (theirs.Count == 0) return;
            var mirrored = HubClient.Mirror(theirs, Array.Empty<PrinterConfig>());
            if (HubClient.SamePrinters(mirrored, _s.Printers)) return;
            Services.Log.Info($"Client: now showing {hub}'s printers ({string.Join(", ", mirrored.Select(p => p.Name))})");
            ((App)Application.Current).ApplyPrinters(mirrored);
        }
        catch (Exception e) { Services.Log.Warn("Couldn't get the server's printers (they can be set up by hand in Settings)", e); }
    }

    async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if (Ask.Show(this, $"Disconnect from {_s.HubName}? This PC will need a new pairing code to connect again.",
                            "Server and clients", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _s.HubKey = null;
        _s.HubName = null;
        _s.Save();
        ClientStatus.Text = "Disconnected. The Library comes from this PC's own Projects folder again.";
        await App.ApplyRoleAsync();
        (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
    }

    bool _moving;

    /// <summary>Move the server to this PC (see ServerMove).</summary>
    async void MoveHere_Click(object sender, RoutedEventArgs e)
    {
        if (_moving) return;
        var old = _s.HubName ?? "the server";
        var testDest = Environment.GetEnvironmentVariable("FORGECONTROL_TEST_MOVE_DEST");   // testing: no dialogs
        if (testDest == null && Ask.Show(this,
                $"Make {Environment.MachineName} the server instead of {old}?\n\n" +
                $"• The Library (all projects, the slicer presets master and queues) is copied here. That can take a while for big projects.\n" +
                $"• The printers, paired PCs, pop-up PCs and alert settings move too.\n" +
                $"• {old} becomes a client of this PC; its Library folder stays there as a backup.\n" +
                $"• Other PCs switch to this PC by themselves the next time they talk to {old} (within two weeks).\n\n" +
                $"Keep this PC on and ForgeControl running here from now on. Next you pick where the Library goes on this PC.",
                "Make this PC the server", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        string dest;
        if (testDest != null) dest = testDest;
        else
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Where should the Library go on this PC? (an empty folder)", InitialDirectory = docs };
            if (dlg.ShowDialog(this) != true) return;
            dest = dlg.FolderName;
            if (Directory.EnumerateFileSystemEntries(dest).Any() && !new[] { ProfileHub.FolderName, ProfileHub.OldFolderName }.Any(n => File.Exists(Path.Combine(dest, n, "manifest.json")))
                && Ask.Show(this, $"{dest} isn't empty. Copy the Library into it anyway?", "Make this PC the server",
                                   MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        }
        _moving = true;
        MoveButton.IsEnabled = false;
        MoveProgress.Visibility = Visibility.Visible;
        try
        {
            await ServerMove.MoveHereAsync(dest, new Progress<(string Text, double Part)>(p => { MoveStatus.Text = p.Text; MoveProgress.Value = p.Part; }));
            (_s.Role switch { "hub" => HubRadio, "client" => ClientRadio, _ => StandaloneRadio }).IsChecked = true;
            Refresh();
        }
        catch (Exception ex)
        {
            MoveStatus.Text = $"Not moved: {PlainError.Text(ex)} Nothing changed on {old}; files already copied here are kept, so trying again picks up where it stopped.";
        }
        finally
        {
            _moving = false;
            MoveButton.IsEnabled = true;
            MoveProgress.Visibility = Visibility.Collapsed;
        }
    }

    void Done_Click(object sender, RoutedEventArgs e) => Close();
}
