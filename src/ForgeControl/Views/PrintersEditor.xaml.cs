using System.Collections.ObjectModel;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Add, rename, re-address and remove printers (name + IP), with a Test button per printer.</summary>
public partial class PrintersEditor : UserControl
{
    public sealed record KindOption(string Value, string Label);

    public static readonly IReadOnlyList<KindOption> Kinds =
    [
        new(PrinterKind.U1, "Snapmaker U1 (MultiACE)"),
        new(PrinterKind.Kobra, "Anycubic Kobra (Rinkhals)"),
    ];

    public sealed class Row : ObservableObject
    {
        string _name = "", _host = "", _status = "", _kind = PrinterKind.U1;
        Brush _statusBrush = Colors2.Gray;
        public string Name { get => _name; set => Set(ref _name, value); }
        public string Host { get => _host; set => Set(ref _host, value); }
        public string Kind { get => _kind; set { if (Set(ref _kind, PrinterKind.Normalize(value))) OnPropertyChanged(nameof(IsKobra)); } }
        public bool IsKobra => PrinterKind.IsKobra(Kind);
        public IReadOnlyList<KindOption> KindOptions => Kinds;
        public string Status { get => _status; set => Set(ref _status, value); }
        public Brush StatusBrush { get => _statusBrush; set => Set(ref _statusBrush, value); }
        public PrinterConfig? Original { get; init; }
    }

    readonly ObservableCollection<Row> _rows = new();
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public PrintersEditor()
    {
        InitializeComponent();
        Rows.ItemsSource = _rows;
    }

    public void Load(IEnumerable<PrinterConfig> printers)
    {
        _rows.Clear();
        foreach (var p in printers) _rows.Add(new Row { Name = p.Name, Host = p.Host, Kind = PrinterKind.Normalize(p.Kind), Original = p });
        if (_rows.Count == 0) _rows.Add(new Row());
    }

    /// <summary>The printers as entered (blank rows ignored), or an error to show.</summary>
    public (List<PrinterConfig> Printers, string? Error) Result()
    {
        var list = new List<PrinterConfig>();
        foreach (var r in _rows)
        {
            var name = r.Name.Trim();
            var host = r.Host.Trim().Replace("http://", "").Replace("https://", "").TrimEnd('/');
            if (name.Length == 0 && host.Length == 0) continue;
            if (name.Length == 0) return (list, $"Give the printer at {host} a name.");
            if (host.Length == 0) return (list, $"Enter the IP address for {name}.");
            if (host.Contains(' ') || host.Contains('/')) return (list, $"\"{host}\" doesn't look like an address.");
            if (list.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                return (list, $"Two printers are called \"{name}\". Names must be different.");

            var keep = r.Original;
            var kind = PrinterKind.Normalize(r.Kind);
            list.Add(new PrinterConfig
            {
                Name = name,
                Host = host,
                Kind = kind,
                // A Kobra on Rinkhals keeps Moonraker on 7125 and its web page on 80.
                MoonrakerPort = PrinterKind.IsKobra(kind) ? 7125 : keep?.MoonrakerPort ?? 7125,
                WebPort = PrinterKind.IsKobra(kind) ? 80 : keep?.WebPort ?? 80,
                PhotoFolder = keep?.PhotoFolder,
                UsbCamera = keep?.UsbCamera ?? false, SmallPicture = keep?.SmallPicture ?? false, SmallCorner = keep?.SmallCorner ?? 2,
                PlugHost = keep?.PlugHost,
            });
        }
        return (list, null);
    }

    void Add_Click(object sender, RoutedEventArgs e) => _rows.Add(new Row());

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Row r }) _rows.Remove(r);
    }

    async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Row r }) return;
        var host = r.Host.Trim().Replace("http://", "").TrimEnd('/');
        if (host.Length == 0) { r.Status = "Enter an address first."; r.StatusBrush = Colors2.Red; return; }
        r.Status = "Checking…";
        r.StatusBrush = Colors2.Gray;
        try
        {
            var info = JsonNode.Parse(await Http.GetStringAsync($"http://{host}:7125/server/info"))?["result"];
            var klippy = info?["klippy_state"]?.ToString() ?? "?";
            var hasAce = false;
            var hasMmu = false;
            try
            {
                var objs = JsonNode.Parse(await Http.GetStringAsync($"http://{host}:7125/printer/objects/list"))?["result"]?["objects"] as JsonArray;
                hasAce = objs?.Any(o => o?.ToString() == "ace") == true;
                hasMmu = objs?.Any(o => o?.ToString() == "mmu") == true;
            }
            catch { }
            r.Status = $"✓ Found it. Klipper is {klippy}" + (r.IsKobra
                ? hasMmu ? ", Rinkhals with an MMU (ACE)." : ", Rinkhals."
                : hasAce ? ", MultiACE is installed." : ".");
            r.StatusBrush = klippy == "ready" ? Colors2.Green : Colors2.Amber;
        }
        catch
        {
            r.Status = "✗ No answer. Check the address, that the printer is on, and that it is on the same network.";
            r.StatusBrush = Colors2.Red;
        }
    }
}
