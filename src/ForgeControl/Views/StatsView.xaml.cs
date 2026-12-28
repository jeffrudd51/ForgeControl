using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Print history and stats across every printer: headline numbers, hours printing per week or month (stacked by
/// printer), a table per printer, and the most printed Gallery projects. Printer history comes from each printer's
/// Moonraker, so it includes prints started anywhere (the slicer, the printer's screen, ForgeControl).
/// </summary>
public partial class StatsView : UserControl
{
    // Categorical slots in fixed order (one per printer, in the order they're set up): the reference palette's
    // light and dark steps: calm ones, so the orange of a running print stays the only bright thing. A 9th printer onwards shares the last slot's gray as "Other".
    static readonly string[] SlotsLight = ["#1d2224", "#3f7488", "#9db4bd", "#a3683a", "#6d6a9c", "#5b7a55", "#97606b", "#7d8583"];
    static readonly string[] SlotsDark = ["#eeeae0", "#7fa0ad", "#4d6872", "#c98d5e", "#9a93c4", "#8fae8b", "#c08d98", "#8f948f"];

    List<StatJob> _jobs = new();
    List<StatProject> _projects = new();
    List<string> _printers = new();
    DateTime? _since;
    int _loading;

    public StatsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Tiles.Columns = ActualWidth < 760 ? 2 : 4;   // 4 across, 2 when narrow
        ShowPowerPrice();
    }

    static IEnumerable<PrinterViewModel> AllPrinters => ((App)Application.Current).Printers;

    bool IsDark => FindResource("TextFillColorPrimaryBrush") is SolidColorBrush b && (b.Color.R + b.Color.G + b.Color.B) / 3 > 128;

    Brush SlotBrush(int i)
    {
        var hex = (IsDark ? SlotsDark : SlotsLight)[Math.Min(i, 7)];
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    Brush Ink(string key) => (Brush)FindResource(key);
    Brush Grid1 => Frozen(IsDark ? "#363d40" : "#d9dedc");
    Brush Baseline => Frozen(IsDark ? "#4a5254" : "#b9c0be");
    static Brush Frozen(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

    void Page_Changed(object sender, RoutedEventArgs e)
    {
        if (Journal == null || Care == null || Numbers == null) return;   // still being built
        Numbers.Visibility = NumbersPage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Journal.Visibility = JournalPage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Care.Visibility = CarePage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded || sender != NumbersPage) Reload();
    }

    /// <summary>Opens on printer care (the "Needs attention" bar) or the journal.</summary>
    public void ShowCare() => CarePage.IsChecked = true;
    public void ShowJournal() => JournalPage.IsChecked = true;

    string _range = "90";

    void Range_Changed(object sender, RoutedEventArgs e)
    {
        _range = (string)((FrameworkElement)sender).Tag;
        if (!IsLoaded) return;
        RangeTitle.Text = _range switch { "30" => "Last 30 days", "90" => "Last 90 days", "365" => "Last 12 months", _ => "All time" };
        Reload();
    }

    /// <summary>The look was switched: the charts are drawn in its colors again.</summary>
    public void Repaint() { if (IsLoaded) Reload(); }
    void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

    /// <summary>Reads every printer's history and the Gallery for the chosen range, then draws everything.</summary>
    public async void Reload()
    {
        if (JournalPage.IsChecked == true) { Journal.Reload(); return; }
        if (CarePage.IsChecked == true) { Care.Reload(); return; }
        var days = int.Parse(_range);
        _since = days > 0 ? DateTime.Today.AddDays(-days + 1) : null;
        var ticket = ++_loading;
        StatusText.Text = "Reading print history…";
        var printers = AllPrinters.ToList();
        var problems = new List<string>();
        var results = await Task.WhenAll(printers.Select(async p =>
        {
            // Just after start a printer may still be connecting: give it 2 seconds, not 15. When it comes back,
            // WatchForOnline reloads the tab.
            if (!p.IsOnline && (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds < 120)
                for (var i = 0; i < 4 && !p.IsOnline; i++) await Task.Delay(500);
            if (!p.IsOnline) { lock (problems) problems.Add($"{p.Name} is offline"); WatchForOnline(p); return new List<StatJob>(); }
            try { return await PrintStats.JobsAsync(p, _since); }
            catch (Exception ex) { lock (problems) problems.Add($"{p.Name}: {PlainError.Text(ex)}"); return new List<StatJob>(); }
        }));
        await Costing.EnsureAsync();   // a client: the server's spool prices
        List<StatProject> projects;
        try { projects = await PrintStats.ProjectsAsync(_since); }
        catch (Exception ex) { problems.Add($"Library: {PlainError.Text(ex)}"); projects = new(); }
        if (ticket != _loading) return;   // a newer reload started meanwhile

        _printers = printers.Select(p => p.Name).ToList();
        _jobs = results.SelectMany(r => r).Where(j => _since == null || j.Started >= _since).ToList();
        _projects = projects;
        StatusText.Text = problems.Count > 0 ? "Not counted: " + string.Join(" · ", problems) + "." : "";
        Render();
    }

    readonly HashSet<PrinterViewModel> _waiting = new();

    /// <summary>A printer left out because it was offline: when it comes back and Stats is on screen, count it in.</summary>
    void WatchForOnline(PrinterViewModel p)
    {
        if (!_waiting.Add(p)) return;
        void Check()
        {
            if (!p.IsOnline) return;
            p.Changed -= Check;
            _waiting.Remove(p);
            if (IsVisible) Reload();
        }
        Dispatcher.BeginInvoke(() => p.Changed += Check);
    }

    void Render()
    {
        RenderTiles();
        RenderChart();
        RenderPrinterTable();
        RenderProjects();
        _ = LoadHumidityAsync();
    }

    // ---- ACE humidity --------------------------------------------------------------------------

    List<HumiditySeries> _humidity = new();

    void HumidityRange_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) _ = LoadHumidityAsync(); }
    void HumidityChart_SizeChanged(object sender, SizeChangedEventArgs e) => RenderHumidity();

    int HumidityDays => int.TryParse((HumidityRange.SelectedItem as ComboBoxItem)?.Tag as string, out var d) ? d : 7;

    async Task LoadHumidityAsync()
    {
        try
        {
            _humidity = App.Settings.IsClient ? await HubClient.HumidityAsync(HumidityDays) : App.Humidity.Since(DateTime.Now.AddDays(-HumidityDays));
        }
        catch (Exception ex) { _humidity = new(); HumidityNote.Text = "Couldn't get the readings from the server: " + PlainError.Text(ex); return; }
        RenderHumidity();
    }

    void RenderHumidity()
    {
        HumidityChart.Children.Clear();
        HumidityLegend.Children.Clear();
        var series = _humidity.Where(s => s.Points.Count > 0).ToList();
        if (series.Count == 0)
        {
            HumidityNote.Text = "No readings yet: ForgeControl notes each ACE's humidity every 10 minutes from now on.";
            return;
        }
        if (HumidityChart.ActualWidth < 100) return;

        Brush BrushFor(HumiditySeries s) => SlotBrush(Math.Max(0, series.IndexOf(s)));
        if (series.Count > 1)
            foreach (var s in series)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
                item.Children.Add(new Border { Width = 10, Height = 3, Background = BrushFor(s), Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(new TextBlock { Text = s.Label, Foreground = Ink("TextFillColorSecondaryBrush"), FontSize = 12 });
                HumidityLegend.Children.Add(item);
            }

        const double left = 44, bottom = 24, top = 8;
        double w = HumidityChart.ActualWidth - left - 4, h = HumidityChart.Height - bottom - top;
        var to = DateTime.Now;
        var from = to.AddDays(-HumidityDays);
        var max = NiceMax(Math.Max(40, series.Max(s => s.Points.Max(p => p.Humidity)) * 1.1));
        double X(DateTime t) => left + w * Math.Clamp((t - from).TotalSeconds / (to - from).TotalSeconds, 0, 1);
        double Y(double rh) => top + h - h * Math.Clamp(rh / max, 0, 1);

        // Gridlines and labels (%), every 10 or 20.
        var step = max <= 50 ? 10 : 20;
        for (var v = 0.0; v <= max + 0.1; v += step)
        {
            var y = Y(v);
            HumidityChart.Children.Add(new Line { X1 = left, X2 = left + w, Y1 = y, Y2 = y, StrokeThickness = 1, Stroke = v == 0 ? Baseline : Grid1, SnapsToDevicePixels = true });
            var label = new TextBlock { Text = $"{v:0}%", FontSize = 11, Foreground = Ink("TextFillColorSecondaryBrush"), TextAlignment = TextAlignment.Right, Width = left - 8 };
            Canvas.SetLeft(label, 0); Canvas.SetTop(label, y - 8);
            HumidityChart.Children.Add(label);
        }
        // Time labels: hours for a day, days otherwise.
        var ticks = HumidityDays == 1 ? Enumerable.Range(0, 5).Select(i => from.AddHours(6 * i)) : Enumerable.Range(0, HumidityDays + 1).Select(i => from.Date.AddDays(i));
        var every = HumidityDays <= 7 ? 1 : 5;
        var n = 0;
        foreach (var t in ticks)
        {
            if (t < from || n++ % every != 0) continue;
            var xl = new TextBlock { Text = HumidityDays == 1 ? t.ToString("h tt") : t.ToString("MMM d"), FontSize = 11, Foreground = Ink("TextFillColorSecondaryBrush") };
            Canvas.SetLeft(xl, X(t) - 4); Canvas.SetTop(xl, top + h + 5);
            HumidityChart.Children.Add(xl);
        }

        foreach (var s in series)
        {
            var brush = BrushFor(s);
            // Drying periods: a soft band in the series' colour behind the line.
            DateTime? dryStart = null;
            void Band(DateTime a, DateTime b)
            {
                var color = ((SolidColorBrush)brush).Color;
                var r = new Rectangle { Width = Math.Max(2, X(b) - X(a)), Height = h, Fill = new SolidColorBrush(Color.FromArgb(18, color.R, color.G, color.B)),
                                        ToolTip = $"{s.Label}: drying {a:ddd h:mm tt} to {b:h:mm tt}" };
                Canvas.SetLeft(r, X(a)); Canvas.SetTop(r, top);
                HumidityChart.Children.Insert(0, r);
            }
            foreach (var p in s.Points)
            {
                if (p.Drying && dryStart == null) dryStart = p.At;
                else if (!p.Drying && dryStart is { } d0) { Band(d0, p.At); dryStart = null; }
            }
            if (dryStart is { } d1) Band(d1, s.Points[^1].At);

            // The line, broken where readings are missing for over an hour (ForgeControl or the printer was off).
            var line = new Polyline { Stroke = brush, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
            HumidityPoint? last = null;
            foreach (var p in s.Points)
            {
                if (last != null && (p.At - last.At).TotalMinutes > 60)
                {
                    HumidityChart.Children.Add(line);
                    line = new Polyline { Stroke = brush, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                }
                line.Points.Add(new Point(X(p.At), Y(p.Humidity)));
                last = p;
            }
            HumidityChart.Children.Add(line);
            line.ToolTip = $"{s.Label}: {s.Points[^1].Humidity:0}% now";
        }

        var now = series.Select(s => $"{s.Label} {s.Points[^1].Humidity:0}% now (lowest {s.Points.Min(p => p.Humidity):0}%, highest {s.Points.Max(p => p.Humidity):0}%)");
        var dryHours = series.Sum(s => s.Points.Zip(s.Points.Skip(1)).Where(x => x.First.Drying).Sum(x => (x.Second.At - x.First.At).TotalHours));
        HumidityNote.Text = string.Join(" · ", now) + (dryHours > 0 ? $". Drying for about {dryHours:0} h in this time (shaded)." : ".");
    }

    // ---- headline numbers -------------------------------------------------------------------

    void RenderTiles()
    {
        var finished = _jobs.Count(j => j.Outcome == StatOutcome.Finished);
        var cancelled = _jobs.Count(j => j.Outcome == StatOutcome.Cancelled);
        var failed = _jobs.Count(j => j.Outcome == StatOutcome.Failed);
        var ended = finished + cancelled + failed;
        var hours = _jobs.Sum(j => j.PrintSeconds) / 3600;
        var grams = _jobs.Sum(j => j.Grams);

        PrintsValue.Text = _jobs.Count.ToString("N0");
        PrintsSub.Text = $"{finished} finished, {cancelled} cancelled, {failed} failed";
        HoursValue.Text = $"{hours:N0}";
        HoursSub.Text = _jobs.Count > 0 ? $"{Fmt.Duration(hours * 3600 / _jobs.Count)} each on average" : "";
        FilamentValue.Text = grams >= 1000 ? $"{grams / 1000:0.0} kg" : $"{grams:0} g";
        var weighed = _jobs.Count(j => j.Grams > 0);
        // Printer history has grams, not spools: costed at the average price (the priced spools, else the default per kg).
        FilamentSub.Text = grams > 0 ? $"about {Costing.Money(grams * Costing.AveragePerGram)}" + (weighed > 0 ? $", {grams / weighed:0} g each on average" : "") : "";
        FinishedValue.Text = ended > 0 ? $"{100.0 * finished / ended:0}%" : "—";
        FinishedSub.Text = ended > 0 ? $"of {ended} prints that ended" : "no prints ended in this range";
    }

    // ---- hours per week / month ------------------------------------------------------------

    sealed record Bucket(DateTime Start, string Label, string Long, double[] Hours, int[] Prints);

    List<Bucket> Buckets()
    {
        var monthly = _since == null || (DateTime.Today - _since.Value).TotalDays > 120;
        var first = _since ?? (_jobs.Count > 0 ? _jobs.Min(j => j.Started).Date : DateTime.Today);
        DateTime Key(DateTime d) => monthly ? new DateTime(d.Year, d.Month, 1) : d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        var list = new List<Bucket>();
        for (var k = Key(first); k <= DateTime.Today; k = monthly ? k.AddMonths(1) : k.AddDays(7))
            list.Add(new Bucket(k,
                monthly ? k.ToString(k.Month == 1 || list.Count == 0 ? "MMM yy" : "MMM") : k.ToString("MMM d"),
                monthly ? k.ToString("MMMM yyyy") : $"Week of {k:ddd MMM d}",
                new double[_printers.Count], new int[_printers.Count]));
        if (list.Count > 48) list = list.TakeLast(48).ToList();   // all time: the last 4 years
        var index = list.Select((b, i) => (b.Start, i)).ToDictionary(x => x.Start, x => x.i);
        foreach (var j in _jobs)
        {
            var p = _printers.IndexOf(j.Printer);
            if (p < 0 || !index.TryGetValue(Key(j.Started), out var bi)) continue;
            list[bi].Hours[p] += j.PrintSeconds / 3600;
            list[bi].Prints[p]++;
        }
        ChartTitle.Text = monthly ? "Hours printing each month" : "Hours printing each week";
        return list;
    }

    void Chart_SizeChanged(object sender, SizeChangedEventArgs e) => RenderChart();

    void RenderChart()
    {
        Chart.Children.Clear();
        Legend.Children.Clear();
        if (_printers.Count == 0 || Chart.ActualWidth < 100) return;
        var buckets = Buckets();

        // Legend: always there with two or more printers (identity never rests on color alone).
        if (_printers.Count > 1)
            for (var i = 0; i < _printers.Count; i++)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
                item.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = SlotBrush(i),
                                               Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(new TextBlock { Text = _printers[i], Foreground = Ink("TextFillColorSecondaryBrush"), FontSize = 12 });
                Legend.Children.Add(item);
            }

        const double left = 44, bottom = 24, top = 8;
        double w = Chart.ActualWidth - left - 4, h = Chart.Height - bottom - top;
        var max = buckets.Count == 0 ? 0 : buckets.Max(b => b.Hours.Sum());
        var scale = NiceMax(max);

        // Gridlines and y labels: hairlines, recessive, at round values (150 h → 50, 100, 150; not 37.5).
        static bool Round(double step)
        {
            var mag = Math.Pow(10, Math.Floor(Math.Log10(step)));
            return new[] { 1, 2, 2.5, 5, 10 }.Any(r => Math.Abs(step / mag - r) < 1e-9);
        }
        var ticks = new[] { 5, 4, 3, 6, 2 }.FirstOrDefault(n => Round(scale / n), 4);
        for (var t = 0; t <= ticks; t++)
        {
            var v = scale * t / ticks;
            var y = top + h - h * t / ticks;
            Chart.Children.Add(new Line { X1 = left, X2 = left + w, Y1 = y, Y2 = y, StrokeThickness = 1, Stroke = t == 0 ? Baseline : Grid1, SnapsToDevicePixels = true });
            var label = new TextBlock { Text = $"{v:0.#} h", FontSize = 11, Foreground = Ink("TextFillColorSecondaryBrush"), TextAlignment = TextAlignment.Right, Width = left - 8 };
            Canvas.SetLeft(label, 0);
            Canvas.SetTop(label, y - 8);
            Chart.Children.Add(label);
        }
        if (buckets.Count == 0) return;

        var slot = w / buckets.Count;
        var barW = Math.Clamp(slot * 0.62, 4, 62);
        var labelEvery = Math.Max(1, (int)Math.Ceiling(56 / slot));
        for (var bi = 0; bi < buckets.Count; bi++)
        {
            var b = buckets[bi];
            var x = left + slot * bi + (slot - barW) / 2;
            var y = top + h;
            var topIndex = Array.FindLastIndex(b.Hours, v => v > 0);
            for (var p = 0; p < _printers.Count; p++)
            {
                if (b.Hours[p] <= 0) continue;
                var segH = Math.Max(1, h * b.Hours[p] / scale);
                var gap = p == topIndex ? 0 : 1;   // a 2px surface gap between stacked segments
                var seg = new Border
                {
                    Width = barW, Height = Math.Max(1, segH - gap), Background = SlotBrush(p),
                    IsHitTestVisible = false,
                };
                y -= segH;
                Canvas.SetLeft(seg, x);
                Canvas.SetTop(seg, y + gap);
                Chart.Children.Add(seg);
            }
            // The hover target is the whole column, wider and taller than the bar.
            var hit = new Rectangle { Width = slot, Height = h, Fill = Brushes.Transparent, ToolTip = BucketTip(b) };
            ToolTipService.SetInitialShowDelay(hit, 100);
            Canvas.SetLeft(hit, left + slot * bi);
            Canvas.SetTop(hit, top);
            Chart.Children.Add(hit);

            if (bi % labelEvery == 0)
            {
                var xl = new TextBlock { Text = b.Label, FontSize = 11, Foreground = Ink("TextFillColorSecondaryBrush"),
                                         Width = slot * labelEvery, TextAlignment = TextAlignment.Left };
                Canvas.SetLeft(xl, left + slot * bi + (slot - barW) / 2);
                Canvas.SetTop(xl, top + h + 5);
                Chart.Children.Add(xl);
            }
        }
        if (ChartTable.Visibility == Visibility.Visible) RenderChartTable(buckets);
    }

    string BucketTip(Bucket b)
    {
        var lines = new List<string> { b.Long };
        for (var p = 0; p < _printers.Count; p++)
            lines.Add($"{_printers[p]}: {b.Hours[p]:0.#} h  ({b.Prints[p]} print{(b.Prints[p] == 1 ? "" : "s")})");
        if (_printers.Count > 1) lines.Add($"Total: {b.Hours.Sum():0.#} h");
        return string.Join("\n", lines);
    }

    static double NiceMax(double v)
    {
        if (v <= 0) return 4;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var step in new[] { 1.0, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (step * mag >= v) return step * mag;
        return 10 * mag;
    }

    void TableToggle_Changed(object sender, RoutedEventArgs e)
    {
        ChartTable.Visibility = TableToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TableToggle.Content = TableToggle.IsChecked == true ? "Hide numbers" : "Show numbers";
        if (TableToggle.IsChecked == true) RenderChartTable(Buckets());
    }

    void RenderChartTable(List<Bucket> buckets)
    {
        var headers = new List<string> { "" }.Concat(_printers.Select(p => p + " (h)")).Concat(_printers.Count > 1 ? ["Total (h)"] : []).ToList();
        var rows = buckets.AsEnumerable().Reverse().Where(b => b.Hours.Sum() > 0).Select(b =>
            new List<string> { b.Long }.Concat(b.Hours.Select(v => v.ToString("0.#"))).Concat(_printers.Count > 1 ? [b.Hours.Sum().ToString("0.#")] : []).ToList()).ToList();
        ChartTable.ItemsSource = null;
        ChartTable.Items.Clear();
        ChartTable.Items.Add(Table(headers, rows, numericFrom: 1));
    }

    // ---- per printer ------------------------------------------------------------------------

    /// <summary>For a test: the page with this history on it.</summary>
    internal void Show(List<string> printers, List<StatJob> jobs) { (_printers, _jobs) = (printers, jobs); RenderTiles(); RenderPrinterTable(); }

    void ShowPowerPrice() => PowerPriceBox.Text = App.Settings.PowerPricePerKwh is > 0 and var v ? v.ToString("0.####") : "";

    void PowerPrice_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) PowerPrice_Changed(sender, e);
    }

    void PowerPrice_Changed(object sender, RoutedEventArgs e)
    {
        if (PowerUse.ParsePrice(PowerPriceBox.Text) is { } v && Math.Abs(v - App.Settings.PowerPricePerKwh) > 1e-6)
        {
            App.Settings.PowerPricePerKwh = v;
            App.Settings.Save();
            RenderPrinterTable();
        }
        ShowPowerPrice();
    }

    void RenderPrinterTable()
    {
        var price = App.Settings.PowerPricePerKwh;
        string Power(double seconds) => PowerUse.KwhText(PowerUse.Kwh(seconds)) + (PowerUse.Cost(seconds, price) is { } cost ? $" · {Costing.Money(cost)}" : "");
        var all = _jobs.Sum(j => j.PrintSeconds);
        PowerNote.Text = $"The printing took about {Power(all)}, counted at {PowerUse.PrintingWatts:0} W: Snapmaker's figure for a U1 while it prints. The ACEs' dryers aren't in it."
            + (price > 0 ? "" : " Fill in your price to see the cost, here and for each print in the Journal.");
        var rows = _printers.Select((name, i) =>
        {
            var js = _jobs.Where(j => j.Printer == name).ToList();
            var fin = js.Count(j => j.Outcome == StatOutcome.Finished);
            var ended = js.Count(j => j.Outcome != StatOutcome.Printing);
            var longest = js.Count > 0 ? js.Max(j => j.PrintSeconds) : 0;
            var grams = js.Sum(j => j.Grams);
            return new List<string>
            {
                name, js.Count.ToString("N0"), $"{js.Sum(j => j.PrintSeconds) / 3600:N0} h",
                grams >= 1000 ? $"{grams / 1000:0.0} kg" : $"{grams:0} g",
                Costing.Money(grams * Costing.AveragePerGram),
                PowerUse.Cost(js.Sum(j => j.PrintSeconds), price) is { } power ? Costing.Money(power) : PowerUse.KwhText(PowerUse.Kwh(js.Sum(j => j.PrintSeconds))),
                ended > 0 ? $"{100.0 * fin / ended:0}%" : "—",
                js.Count(j => j.Outcome == StatOutcome.Cancelled).ToString(), js.Count(j => j.Outcome == StatOutcome.Failed).ToString(),
                longest > 0 ? Fmt.Duration(longest) : "—",
                js.Count > 0 ? js.Max(j => j.Started).ToString("MMM d, h:mm tt") : "—",
            };
        }).ToList();
        PrinterTable.Children.Clear();
        PrinterTable.Children.Add(Table(["Printer", "Prints", "Hours", "Filament", "Cost", "Electricity", "Finished", "Cancelled", "Failed", "Longest", "Last print"],
                                        rows, numericFrom: 1, dots: true));
    }

    // ---- Gallery projects -------------------------------------------------------------------

    void RenderProjects()
    {
        var top = _projects.Take(10).Select(p => new List<string>
        {
            p.Name, p.Prints.ToString(), $"{p.Hours:0.#} h", Costing.Money(p.Cost), p.Last.ToString("MMM d, yyyy"),
        }).ToList();
        ProjectTable.Children.Clear();
        ProjectsEmpty.Visibility = top.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (top.Count > 0) ProjectTable.Children.Add(Table(["Project", "Prints", "Hours", "Filament cost", "Last printed"], top, numericFrom: 1));
    }

    // ---- a simple table ---------------------------------------------------------------------

    /// <summary>A header row and rows of text; columns from <paramref name="numericFrom"/> on are right-aligned with tabular figures.</summary>
    Grid Table(List<string> headers, List<List<string>> rows, int numericFrom, bool dots = false)
    {
        var g = new Grid();
        for (var c = 0; c < headers.Count; c++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(1.6, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r <= rows.Count; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < headers.Count; c++)
            Put(g, new TextBlock { Text = headers[c], Style = (Style)FindResource("ColHead"), TextAlignment = c >= numericFrom ? TextAlignment.Right : TextAlignment.Left }, 0, c);
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < headers.Count && c < rows[r].Count; c++)
            {
                var text = new TextBlock
                {
                    Text = rows[r][c], Margin = new Thickness(0, 5, 0, 5), TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = c >= numericFrom ? TextAlignment.Right : TextAlignment.Left,
                    FontWeight = c == 0 ? FontWeights.SemiBold : FontWeights.Normal, ToolTip = c == 0 ? rows[r][c] : null,
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
                if (c == 0 && dots)
                {
                    var cell = new StackPanel { Orientation = Orientation.Horizontal };
                    cell.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = SlotBrush(r),
                                                   Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                    cell.Children.Add(text);
                    Put(g, cell, r + 1, c);
                }
                else Put(g, text, r + 1, c);
            }
        return g;
    }

    static void Put(Grid g, UIElement e, int row, int col)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        if (e is FrameworkElement fe && col > 0) fe.Margin = new Thickness(12, fe.Margin.Top, 0, fe.Margin.Bottom);
        g.Children.Add(e);
    }
}
