using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>The Queue tab's timeline: a row per printer, a block per plate as long as it prints, and the line of now.</summary>
public partial class QueueView
{
    const double RowHeight = 172, BlockHeight = 112, HeadHeight = 66;

    void Line_SizeChanged(object sender, SizeChangedEventArgs e) { if (LineScroller.IsVisible && e.WidthChanged) DrawLine(); }

    static string Clock(DateTime t) => t.ToString("h:mm tt");

    Brush Paint(string key) => (Brush)FindResource(key);

    void DrawLine()
    {
        var now = DateTime.Now;
        var printers = TheApp.Printers;
        var plan = QueuePlan.Build(now, printers.Select(p =>
        {
            var on = p.PrintState is "printing" or "paused";
            var item = _items.FirstOrDefault(i => i.Status == "printing" && i.Printer == p.Name);
            var started = item?.Started ?? now.AddMinutes(-30);
            return new PlanPrinter(p.Name, p.IsOnline, on ? started : null, on ? p.EndsAt ?? now.AddMinutes(30) : null);
        }).ToList(), _items);

        var from = now.AddMinutes(-55);
        var last = plan.Count == 0 ? now : plan.Max(b => b.To);
        var room = Math.Max(300, LineScroller.ActualWidth - Names.Width - 18);
        var hours = Math.Clamp((last - from).TotalHours + 1.5, 10, 24 * 14);
        var perHour = Math.Max(66, room / hours);
        var width = Math.Max(room, perHour * hours);
        double X(DateTime t) => (t - from).TotalHours * perHour;

        Names.Children.Clear();
        Hours.Children.Clear();
        var height = HeadHeight + RowHeight * printers.Count;
        (Hours.Width, Hours.Height, Names.Height) = (width, height, height);

        void Put(Canvas on, UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); on.Children.Add(e); }

        // The nights, a shade darker, and a line every other hour.
        for (var day = from.Date.AddDays(-1); day <= last.Date.AddDays(2); day = day.AddDays(1))
        {
            var (a, z) = (Math.Max(0, X(day.AddHours(QueuePlan.NightFrom))), Math.Min(width, X(day.AddDays(1).AddHours(QueuePlan.NightTo))));
            if (z > a) Put(Hours, new Rectangle { Width = z - a, Height = height, Fill = Paint("LookNightBrush") }, a, 0);
        }
        Put(Hours, new Rectangle { Width = width, Height = 1, Fill = Paint("CardStrokeColorDefaultBrush") }, 0, 0);
        var step = perHour * 2 >= 100 ? 2 : perHour * 3 >= 100 ? 3 : 4;
        for (var t = from.Date; X(t) < width; t = t.AddHours(step))
        {
            if (X(t) < 0) continue;
            Put(Hours, new Rectangle { Width = 1, Height = height, Fill = Paint("CardStrokeColorDefaultBrush") }, X(t), 0);
            Put(Hours, new TextBlock { Text = t.Hour == 0 ? $"{t:ddd} 12 AM" : t.ToString("h tt"), FontSize = 14, Foreground = Paint("TextFillColorSecondaryBrush") }, X(t) + 9, 11);
        }

        // Under the plates, so it never crosses their words.
        if (TryFindResource("BrandEmberBrush") is Brush heat) Put(Hours, new Rectangle { Width = 3, Height = height, Fill = heat, ToolTip = $"Now, {Clock(now)}" }, X(now) - 1, 0);

        for (var r = 0; r < printers.Count; r++)
        {
            var p = printers[r];
            var y = HeadHeight + RowHeight * r;
            var name = new StackPanel { Width = Names.Width - 14 };
            name.Children.Add(new TextBlock { Text = p.Name, FontSize = 23, FontWeight = FontWeights.SemiBold, FontStretch = FontStretches.Condensed, TextTrimming = TextTrimming.CharacterEllipsis });
            name.Children.Add(new TextBlock { Text = p.PrintState is "printing" && p.EtaText.Length > 0 ? p.EtaText : !p.IsOnline ? "Offline" : PrintProjectWindow.PrinterState(p),
                                              FontSize = 14, Foreground = Paint("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap });
            Put(Names, name, 0, y + 2);

            var mine = plan.Where(b => b.Printer == p.Name).OrderBy(b => b.From).ToList();
            var drawnTo = 0.0;
            foreach (var b in mine)
            {
                var x = Math.Max(0, X(b.From));
                // A six-minute plate still has to be readable, when the next one leaves room for it.
                var next = mine.FirstOrDefault(o => o.From >= b.To && o != b);
                var most = (next == null ? width : X(next.From)) - x;
                var w = Math.Max(3, Math.Max(X(b.To) - x, Math.Min(96, most - 4)));
                Put(Hours, Block(b, p, w), x, y);
                if (b.BedWaits is { } since)
                {
                    var start = Math.Max(X(since), drawnTo) + 14;   // a short plate is drawn wider than its time
                    var wait = x - start - 10;
                    if (wait > 90)
                        Put(Hours, new TextBlock { Text = $"Bed waits for you\nfrom {Clock(since)}", FontSize = 14, Width = Math.Min(wait, 170), TextWrapping = TextWrapping.Wrap, Foreground = Paint("LookWarnBrush") }, start, y + 30);
                }
                drawnTo = x + w;
            }
        }

    }

    FrameworkElement Block(PlanBlock b, PrinterViewModel p, double w)
    {
        var item = b.Item;
        var title = item != null ? (item.MultiPlate ? $"{item.Project}, {item.PlateLabel.ToLowerInvariant()}" : item.Project) : p.JobTitle;
        var line = b.Printing ? (p.EtaText.Length > 0 ? p.EtaText : p.StatusText)
                 : item?.StartAt is { } at ? $"Starts by itself {(at.ToLocalTime().Date == DateTime.Today ? "at " : "")}{StartLater.Say(at.ToLocalTime(), DateTime.Now)}. Keep the bed clear."
                 : $"{Dur(item?.Seconds ?? 0)}, done about {Clock(b.To)}";

        var body = new DockPanel { Margin = new Thickness(13, 11, 8, 4) };
        if (item != null && w >= 190)
        {
            var img = new Image { Width = 62, Height = 62, Stretch = Stretch.Uniform };
            var back = new Border { Width = 62, Height = 62, Child = img, Background = Paint("PictureBackBrush"), Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(back, Dock.Left);
            body.Children.Add(back);
            _ = LoadThumbAsync(item, img);
        }
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = w < 190 ? TextWrapping.NoWrap : TextWrapping.Wrap, MaxHeight = 40, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = line, FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxHeight = 36, TextTrimming = TextTrimming.CharacterEllipsis });
        body.Children.Add(text);

        var stripe = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 13 };
        DockPanel.SetDock(stripe, Dock.Bottom);
        foreach (var c in b.Printing || item == null ? new List<string>() : item.Colors) stripe.Children.Add(new Rectangle { Fill = Colors2.FromHex(c) ?? Colors2.Gray });
        if (b.Printing && TryFindResource("BrandEmberBrush") is Brush heat) stripe.Children.Add(new Rectangle { Fill = heat });

        var all = new DockPanel();
        all.Children.Add(stripe);
        if (w >= 60) all.Children.Add(body);
        var tip = $"{title}\n{(b.Printing ? "" : $"{b.From:ddd h:mm tt} to {b.To:ddd h:mm tt}\n")}{line}" + (item?.Moves.Length > 0 ? $"\nPrint with {item.Moves}" : "") + (item == null || b.Printing ? "" : "\nClick for more");
        var button = new Button { Style = (Style)FindResource("FlatTile"), Width = w, Height = BlockHeight, Content = all, ToolTip = tip, VerticalContentAlignment = VerticalAlignment.Stretch };
        button.SetResourceReference(BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        button.SetResourceReference(BorderBrushProperty, "ControlStrongStrokeColorDefaultBrush");
        System.Windows.Automation.AutomationProperties.SetName(button, $"{title} on {p.Name}. {line}");
        button.Click += (_, _) =>
        {
            if (b.Printing) { if (Window.GetWindow(this) is MainWindow main) main.ScrollTo(p.Name); }
            else if (item != null) BlockMenu(item, p, button).IsOpen = true;
        };
        return button;
    }

    /// <summary>What the list's buttons do, for a block on the timeline.</summary>
    ContextMenu BlockMenu(QueueItem item, PrinterViewModel p, FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string text, Action go, bool on = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = on && !_busy };
            mi.Click += (_, _) => go();
            menu.Items.Add(mi);
        }
        var same = _items.Where(i => i.Status == "queued" && i.For == item.For && (item.For != null || i.Folder == item.Folder)).OrderBy(i => i.StartAt == null).ThenBy(i => i.Order).ToList();
        var at = same.FindIndex(i => i.Folder == item.Folder && i.Plate == item.Plate);
        Add($"Start now on {p.Name}…", () => _ = StartNowAsync(item, p), p.CanStartPrint && at == 0);
        if (item.StartAt != null) Add("Don't start it by itself", () => _ = EditAsync("startat", item));
        else if (item.For != null) Add("Start later…", () => StartLaterPopup.Show(anchor, p.Name, item.Seconds, t => _ = EditAsync("startat", item, at: t)), p.CanStartPrint && at == 0);
        menu.Items.Add(new Separator());
        Add("Print it earlier", () => _ = EditAsync("up", item), at > 0 && item.StartAt == null && same[at - 1].StartAt == null);   // a plate with a start time stays first
        Add("Print it later in the row", () => _ = EditAsync("down", item), at >= 0 && at < same.Count - 1 && item.StartAt == null);
        foreach (var other in TheApp.Printers.Where(o => o.Name != item.For)) Add($"Give it to {other.Name}", () => _ = EditAsync("assign", item, other.Name));
        if (item.For != null && item.PoolPrinters.Count > 0) Add("Give it to any free printer", () => _ = EditAsync("assign", item, null));
        menu.Items.Add(new Separator());
        Add("Take it off the queue", () => _ = EditAsync("remove", item));
        return menu;
    }
}
