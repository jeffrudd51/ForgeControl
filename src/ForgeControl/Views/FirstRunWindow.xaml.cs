using System.IO;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// The setup guide on a first install: what this PC is (just this PC / hub / client), then either the
/// hub connection, or the Gallery folder, printers and the slicer; then Claude and the last bits.
/// Nothing is saved until Finish.
/// </summary>
public partial class FirstRunWindow : Window
{
    readonly AppSettings _s = App.Settings;
    readonly Dictionary<PrinterConfig, string?> _photos = new();
    List<StackPanel> _pages = new();
    int _at;
    // Client: what pairing gave us.
    string? _hubAddress, _hubName, _hubKey, _hubVersion;
    List<PrinterConfig>? _hubPrinters;

    public static bool Run() => new FirstRunWindow().ShowDialog() == true;

    FirstRunWindow()
    {
        InitializeComponent();
        WelcomeVersion.Text = $"Version {Installer.Version}";
        Editor.Load(Array.Empty<PrinterConfig>());
        FolderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ForgeControl", "Projects");
        Pages();
        Show(0);
    }

    string Role => HubRadio.IsChecked == true ? "hub" : ClientRadio.IsChecked == true ? "client" : "standalone";

    void Pages() => _pages = Role == "client"
        ? new() { RolePage, ConnectPage, ClaudePage, ExtrasPage }
        : new() { RolePage, FolderPage, PrintersPage, SlicerPage, ClaudePage, ExtrasPage };

    void Show(int i)
    {
        _at = i;
        foreach (var p in new[] { RolePage, ConnectPage, FolderPage, PrintersPage, SlicerPage, ClaudePage, ExtrasPage })
            p.Visibility = p == _pages[i] ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
        NextButton.Content = i == _pages.Count - 1 ? "Finish" : "Next";
        StepText.Text = $"Step {i + 1} of {_pages.Count}";
        ErrorText.Text = "";

        var page = _pages[i];
        if (page == FolderPage)
            FolderLead.Text = Role == "hub"
                ? "Each saved project gets its own numbered folder here, with its sliced files, pictures, slicer project, notes and print history. The Library stays on this PC; your other devices work with it through the server, so nothing needs to be synced."
                : "Each saved project gets its own numbered folder here, with its sliced files, pictures, slicer project, notes and print history.";
        if (page == SlicerPage) CheckSlicer();
        if (page == ExtrasPage) BuildExtras();
        if (page == ConnectPage) AddressBox.Focus();
    }

    void Next_Click(object sender, RoutedEventArgs e)
    {
        var page = _pages[_at];
        if (page == RolePage) Pages();
        var error = Check(page);
        if (error != null) { ErrorText.Text = error; return; }
        if (_at == _pages.Count - 1) { Finish(); return; }
        Show(_at + 1);
    }

    void Back_Click(object sender, RoutedEventArgs e) { if (_at > 0) Show(_at - 1); }

    void Quit_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>What's missing on this page, or null.</summary>
    string? Check(StackPanel page)
    {
        if (page == ConnectPage && _hubKey == null) return "Connect to your server to continue.";
        if (page == FolderPage)
        {
            var f = FolderBox.Text.Trim();
            if (f.Length == 0 || !Path.IsPathFullyQualified(f)) return "Choose a folder for your Library to continue.";
        }
        if (page == PrintersPage)
        {
            if (Editor.Result().Error is { } error) return error;
        }
        return null;
    }

    // ---- Client ------------------------------------------------------------------------------
    async void Connect_Click(object sender, RoutedEventArgs e)
    {
        var address = AddressBox.Text.Trim();
        var code = new string(CodeBox.Text.Where(char.IsDigit).ToArray());
        if (address.Length == 0) { ConnectStatus.Text = "Enter the server's address."; return; }
        if (code.Length != 6) { ConnectStatus.Text = "The pairing code has 6 digits."; return; }
        ConnectButton.IsEnabled = false;
        ConnectStatus.Text = "Connecting…";
        try
        {
            var hello = await HubClient.HelloAsync(address);
            var reply = await HubClient.PairAsync(address, code, Environment.MachineName);
            (_hubAddress, _hubName, _hubKey, _hubVersion) = (address, reply.Hub, reply.Key, hello.Version);
            // Printers come from the hub (asked with the new key).
            var (oldAddr, oldKey) = (_s.HubAddress, _s.HubKey);
            (_s.HubAddress, _s.HubKey) = (address, reply.Key);
            try { _hubPrinters = HubClient.ToConfigs(await HubClient.PrintersAsync()); }
            finally { (_s.HubAddress, _s.HubKey) = (oldAddr, oldKey); }
            ConnectStatus.Text = $"Connected to {reply.Hub} (ForgeControl {hello.Version})."
                + (_hubPrinters.Count > 0 ? $"\nPrinters on the server: {string.Join(", ", _hubPrinters.Select(p => p.Name))}." : "\nNo printers are set up on the server yet.");
            CodeBox.IsEnabled = AddressBox.IsEnabled = false;
        }
        catch (HubClient.HubException ex) { ConnectStatus.Text = ex.Message; ConnectButton.IsEnabled = true; }
        catch (Exception ex) { ConnectStatus.Text = "Couldn't connect to the server: " + PlainError.Text(ex); ConnectButton.IsEnabled = true; }
    }

    // ---- Gallery folder ----------------------------------------------------------------------
    void Folder_Changed(object sender, TextChangedEventArgs e)
    {
        var p = FolderBox.Text.Trim();
        FolderHint.Text = p.Length == 0 || !Path.IsPathFullyQualified(p) ? "Enter a full folder path, or choose one with Browse."
            : Directory.Exists(p) ? $"Existing folder with {ProjectStore.List(p).Count} saved projects. They'll appear in your Library."
            : "This folder will be created.";
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Library folder" };
        var start = FolderBox.Text.Trim();
        while (!string.IsNullOrEmpty(start) && !Directory.Exists(start)) start = Path.GetDirectoryName(start);
        if (!string.IsNullOrEmpty(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) == true) FolderBox.Text = dlg.FolderName;
    }

    // ---- The slicer ------------------------------------------------------------------------------
    void CheckSlicer_Click(object sender, RoutedEventArgs e) => CheckSlicer();

    void CheckSlicer()
    {
        SlicerProfiles.Reload();
        var exe = SlicerProfiles.Exe;
        SlicerFound.Text = exe != null
            ? $"✓  {SlicerProfiles.SlicerName} is set up ({exe})."
            : $"{SlicerProfiles.SlicerName} isn't set up on this PC yet. Sliced files can still be printed; converting and re-slicing projects need it.";
        ProfileList.Children.Clear();
        if (exe == null) return;
        var (printers, _) = Editor.Result();
        U1Printers.Ensure(printers);   // a printer with no preset gets one, ready to slice for
        var machines = SlicerProfiles.MachineProfiles();
        foreach (var p in printers)
        {
            var m = machines.FirstOrDefault(x => string.Equals(x.Host, p.Host, StringComparison.OrdinalIgnoreCase));
            var text = m.Name != null
                ? $"✓  {p.Name} ({p.Host}) → {m.Name}, Z offset {SlicerProfiles.ZOffset(m.Name):+0.00;-0.00;0} mm"
                : $"⚠  {p.Name} ({p.Host}): no {SlicerProfiles.SlicerName} printer profile uses this address. In {SlicerProfiles.SlicerName}, set the printer profile's print host to {p.Host}, then choose Check again.";
            ProfileList.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) });
        }
        if (machines.Count == 0)
            ProfileList.Children.Add(new TextBlock { Text = $"No printer profiles of your own in {SlicerProfiles.SlicerName} yet.", TextWrapping = TextWrapping.Wrap });
    }

    // ---- Last bits ---------------------------------------------------------------------------
    void BuildExtras()
    {
        var hub = Role == "hub";
        HubNote.Visibility = hub ? Visibility.Visible : Visibility.Collapsed;
        if (StartupBox.Tag == null) { StartupBox.IsChecked = hub; StartupBox.Tag = true; }
        PhotoRows.Children.Clear();
        var printers = Role == "client" ? _hubPrinters ?? new() : Editor.Result().Printers;
        foreach (var p in printers)
        {
            var key = _photos.Keys.FirstOrDefault(k => k.Name == p.Name) ?? p;
            if (!_photos.ContainsKey(key)) _photos[key] = null;
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var pick = new Button { Content = "Choose…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(pick, Dock.Right);
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            void ShowLabel() => label.Text = $"{p.Name}:  {_photos[key] ?? "not set"}";
            pick.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = $"{p.Name}: phone photo folder" };
                if (dlg.ShowDialog(this) == true) { _photos[key] = dlg.FolderName; ShowLabel(); }
            };
            ShowLabel();
            row.Children.Add(pick);
            row.Children.Add(label);
            PhotoRows.Children.Add(row);
        }
    }

    void Finish()
    {
        try
        {
            _s.Role = Role;
            if (Role == "client")
            {
                (_s.HubAddress, _s.HubName, _s.HubKey, _s.HubVersion) = (_hubAddress, _hubName, _hubKey, _hubVersion);
                _s.Printers = _hubPrinters ?? new();
                _s.ProjectsFolder = null;
            }
            else
            {
                var folder = FolderBox.Text.Trim();
                Directory.CreateDirectory(folder);
                _s.ProjectsFolder = folder;
                _s.Printers = Editor.Result().Printers;
            }
            foreach (var p in _s.Printers)
                p.PhotoFolder = _photos.FirstOrDefault(kv => kv.Key.Name == p.Name).Value;
            _s.SetupDone = true;
            _s.CloseToTray = TrayBox.IsChecked == true;
            _s.TrashPhotosAfterSuccess = false;
            _s.Save();
            try { StartupRegistration.Set(StartupBox.IsChecked == true); } catch { }
            DialogResult = true;
        }
        catch (Exception ex) { ErrorText.Text = "Setup couldn't be completed: " + PlainError.Text(ex); }
    }
}
