using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Microsoft.Win32;

namespace ForgeControl.Views;

/// <summary>
/// The print journal, in the Stats tab: every print with its camera picture, the settings it really used and your thumb.
/// Pick a filament to see what its good prints have in common.
/// </summary>
public sealed class JournalView : UserControl
{
    const int Page = 30;
    readonly ComboBox _filament = new() { MinWidth = 220 }, _show = new() { Width = 150, Margin = new Thickness(10, 0, 0, 0) };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    readonly StackPanel _list = new() { MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly Border _lesson = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(18, 14, 18, 14), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
    readonly Dictionary<string, ImageSource?> _pictures = new();
    readonly HashSet<string> _open = new();
    JournalPage _page = new([], 0, [], null, 0);
    int _take = Page, _ticket;
    bool _filling;

    public JournalView()
    {
        foreach (var (text, tag) in new[] { ("All prints", ""), ("Good ones", "good"), ("Bad ones", "bad"), ("No thumb yet", "unrated") }) _show.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        _show.SelectedIndex = 0;
        _filament.Items.Add(new ComboBoxItem { Content = "Every filament", Tag = "" });
        _filament.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(_filament, "Filament");
        System.Windows.Automation.AutomationProperties.SetName(_show, "Which prints");
        _filament.SelectionChanged += (_, _) => { if (!_filling) { _take = Page; Reload(); } };
        _show.SelectionChanged += (_, _) => { if (!_filling) { _take = Page; Reload(); } };
        _status.SetResourceReference(StyleProperty, "Caption");
        _lesson.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        _lesson.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        bar.Children.Add(_filament);
        bar.Children.Add(_show);
        bar.Children.Add(_status);
        var body = new StackPanel { MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(_lesson);
        body.Children.Add(_list);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        // The cards stretch to the tab, up to the widest that reads well.
        scroll.SizeChanged += (_, e) => body.Width = Math.Clamp(e.NewSize.Width - 14, 300, 1100);
        var root = new DockPanel { Margin = new Thickness(22, 0, 22, 14) };
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(scroll);
        Content = root;

        // Not while a note is being typed: the list would be made again under it.
        void OnChanged() { if (IsVisible && Keyboard.FocusedElement is not TextBox) Reload(); }
        Loaded += (_, _) => { if (App.Journal != null && !App.Settings.IsClient) App.Journal.Changed += OnChanged; };
        Unloaded += (_, _) => { if (App.Journal != null) App.Journal.Changed -= OnChanged; };
    }

    static string Picked(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
    Brush Ink(string key) => (Brush)FindResource(key);

    public async void Reload()
    {
        var ticket = ++_ticket;
        var (filament, show) = (Picked(_filament) is { Length: > 0 } f ? f : null, Picked(_show) is { Length: > 0 } s ? s : null);
        try
        {
            var page = App.Settings.IsClient ? await HubClient.JournalAsync(filament, show, 0, _take) : App.Journal.Page(filament, show, 0, _take);
            if (ticket == _ticket) Fill(page);
        }
        catch (Exception e) { if (ticket == _ticket) _status.Text = "Couldn't get the journal from the server: " + PlainError.Text(e); }
    }

    public void Fill(JournalPage page)
    {
        _page = page;
        _filling = true;
        var picked = Picked(_filament);
        if (!_filament.Items.Cast<ComboBoxItem>().Skip(1).Select(i => (string)i.Tag).SequenceEqual(page.Filaments))
        {
            while (_filament.Items.Count > 1) _filament.Items.RemoveAt(1);
            foreach (var n in page.Filaments) _filament.Items.Add(new ComboBoxItem { Content = n, Tag = n });
            _filament.SelectedItem = _filament.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == picked) ?? _filament.Items[0];
        }
        _filling = false;
        _status.Text = page.Total == 0 ? "" : $"{page.Total} print{(page.Total == 1 ? "" : "s")}";
        ShowLesson(picked);
        _list.Children.Clear();
        foreach (var e in page.Entries) _list.Children.Add(Card(e));
        if (page.Entries.Count == 0)
            _list.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Caption"),
                Text = picked.Length > 0 || Picked(_show).Length > 0 ? "None here." : "No prints yet. Every print goes in here when it ends, with its picture and the settings it used.",
            });
        if (page.Total > page.Entries.Count)
        {
            var more = new Button { Content = "Show more", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 4, 0, 12) };
            more.Click += (_, _) => { _take = Math.Min(200, _take + Page); Reload(); };
            if (_take < 200) _list.Children.Add(more);
        }
    }

    void ShowLesson(string filament)
    {
        _lesson.Visibility = filament.Length > 0 && (_page.Lesson != null || _page.Need > 0) ? Visibility.Visible : Visibility.Collapsed;
        if (_lesson.Visibility != Visibility.Visible) return;
        var p = new StackPanel();
        if (_page.Lesson is { } l)
        {
            p.Children.Add(new TextBlock { Text = $"What your good {l.Filament} prints used", FontSize = 15, FontWeight = FontWeights.SemiBold });
            p.Children.Add(new TextBlock { Text = $"From {l.Good} with a thumb up{(l.Bad > 0 ? $" and {l.Bad} with a thumb down" : "")}. It shows what went together, not what caused it.",
                                           Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) });
            foreach (var line in l.Lines)
                p.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1), FontWeight = line.Contains("bad ones") ? FontWeights.SemiBold : FontWeights.Normal });
            if (l.Lines.Count == 0) p.Children.Add(new TextBlock { Text = "They were all printed differently, so no setting stands out yet.", TextWrapping = TextWrapping.Wrap });
        }
        else p.Children.Add(new TextBlock { Text = $"Give {_page.Need} more good {filament} print{(_page.Need == 1 ? "" : "s")} a thumb up, and this shows the settings they share.", TextWrapping = TextWrapping.Wrap });
        _lesson.Child = p;
    }

    // ---- one print -----------------------------------------------------------------------------------

    Border Card(JournalEntry e)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        g.ColumnDefinitions.Add(new ColumnDefinition());

        var frame = new Border { Width = 224, Height = 126, CornerRadius = new CornerRadius(3), Background = Ink("ControlFillColorSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
        frame.Child = new TextBlock { Text = "No picture", Style = (Style)FindResource("Caption"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if ((e.Picture ?? e.FirstLayerPicture) != null) _ = PictureAsync(e, e.Picture == null, frame);
        g.Children.Add(frame);

        var text = new StackPanel();
        Grid.SetColumn(text, 1);
        var top = new DockPanel();
        var thumbs = new StackPanel { Orientation = Orientation.Horizontal };
        thumbs.Children.Add(Thumb(e, true));
        thumbs.Children.Add(Thumb(e, false));
        DockPanel.SetDock(thumbs, Dock.Right);
        top.Children.Add(thumbs);
        top.Children.Add(new TextBlock { Text = e.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = e.Title });
        text.Children.Add(top);
        text.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
            Text = string.Join("  ·  ", new[]
            {
                e.Started.ToString("MMM d, yyyy h:mm tt"), App.Settings.CurrentPrinterName(e.Printer), Time(e.Seconds), e.Grams > 0 && e.Finished ? $"{e.Grams:0} g" : "",
                PowerUse.Cost(e.Seconds, App.Settings.PowerPricePerKwh) is >= 0.005 and var power ? $"{Costing.Money(power)} of electricity" : "",
                e.Outcome switch { "cancelled" => "cancelled", "failed" => "failed", _ => "" }, e.Test ? "test print" : "",
            }.Where(s => s.Length > 0)),
        });
        if (e.Filaments.Count > 0)
        {
            var fils = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var f in e.Filaments)
            {
                fils.Children.Add(new System.Windows.Shapes.Ellipse { Width = 11, Height = 11, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Fill = Colors2.FromHex(f.Color) ?? Brushes.Gray, Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)) });
                fils.Children.Add(new TextBlock { Text = f.Preset.Length > 0 ? f.Preset : f.Type, Margin = new Thickness(0, 0, 14, 0) });
            }
            text.Children.Add(fils);
        }
        text.Children.Add(new TextBlock { Text = Short(e), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        if (e.FirstLayer is { Length: > 0 } fl) text.Children.Add(new TextBlock { Text = "First layer: " + fl, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

        var note = new TextBox { Text = e.Note, MaxLength = 500, ToolTip = "A note about this print" };
        System.Windows.Automation.AutomationProperties.SetName(note, $"Note about {e.Title}");
        note.LostFocus += async (_, _) => { if (note.Text.Trim() != e.Note) await EditAsync(new JournalEdit(e.Id, Note: note.Text)); };
        note.KeyDown += (_, k) => { if (k.Key == Key.Enter) { k.Handled = true; Keyboard.ClearFocus(); } };
        var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = e.Note.Length > 0 || e.Good != null ? Visibility.Visible : Visibility.Collapsed };
        line.Children.Add(new TextBlock { Text = "Note", Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        line.Children.Add(note);
        text.Children.Add(line);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        if (e.Settings.Count > 0)
        {
            var all = new Button { Content = _open.Contains(e.Id) ? "Hide the settings" : "All settings", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            all.Click += (_, _) => { if (!_open.Remove(e.Id)) _open.Add(e.Id); Fill(_page); };
            buttons.Children.Add(all);
        }
        var fix = new Button { Content = "Fix my print", Padding = new Thickness(12, 4, 12, 4), ToolTip = "Claude looks at a photo of it next to these settings and suggests one change" };
        fix.Click += (_, _) => FixMenu(fix, e).IsOpen = true;
        buttons.Children.Add(fix);
        text.Children.Add(buttons);
        if (_open.Contains(e.Id)) text.Children.Add(AllSettings(e));
        g.Children.Add(text);
        return new Border
        {
            Child = g, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            Background = Ink("CardBackgroundFillColorDefaultBrush"), BorderBrush = Ink("CardStrokeColorDefaultBrush"),
        };
    }

    static string Time(double s) => s < 60 ? "" : s >= 3600 ? $"{(int)(s / 3600)} h {(int)(s % 3600 / 60)} min" : $"{(int)(s / 60)} min";

    /// <summary>The line of settings on a card: the ones you'd look at first.</summary>
    static string Short(JournalEntry e)
    {
        if (e.Settings.Count == 0) return "Its file is gone from the printer, so the settings aren't known.";
        var s = e.Settings;
        string Say(string key, string after) => s.TryGetValue(key, out var v) ? v + after : "";
        var f = e.Filaments.MaxBy(f => f.Grams);
        return string.Join("  ·  ", new[]
        {
            e.Process, Say("layer_height", " mm layers"), Say("wall_loops", s.GetValueOrDefault("wall_loops") == "1" ? " wall" : " walls"), Say("sparse_infill_density", " infill"),
            Say("outer_wall_speed", " mm/s outer walls"), s.GetValueOrDefault("enable_support") == "1" ? "supports" : "",
            f?.Settings.GetValueOrDefault("nozzle_temperature") is { } t ? $"{t} °C" : "", f?.Settings.GetValueOrDefault("bed") is { } b ? $"bed {b} °C" : "",
        }.Where(x => x.Length > 0));
    }

    FrameworkElement AllSettings(JournalEntry e)
    {
        var p = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        void Block(string title, IEnumerable<(string Name, string Value)> rows)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 32, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            void Cell(string t, int col, bool strong, int span = 1)
            {
                var b = new TextBlock { Text = t, Margin = new Thickness(0, 1, 16, 1), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal };
                if (col == 0 && !strong) b.Foreground = Ink("TextFillColorSecondaryBrush");
                Grid.SetRow(b, g.RowDefinitions.Count - 1); Grid.SetColumn(b, col); Grid.SetColumnSpan(b, span);
                g.Children.Add(b);
            }
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(title, 0, true, 2);
            foreach (var (n, v) in rows) { g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Cell(n, 0, false); Cell(v, 1, false); }
            p.Children.Add(g);
        }
        Block(e.Process.Length > 0 ? e.Process : "Print settings", PrintJournal.PrintKeys.Where(k => e.Settings.ContainsKey(k.Key)).Select(k => (k.Name, PrintJournal.SayPlain(k.Key, e.Settings[k.Key], k.Unit))));
        foreach (var f in e.Filaments)
            Block($"T{f.Head} {f.Preset}", PrintJournal.FilamentKeys.Where(k => f.Settings.ContainsKey(k.Key)).Select(k => (k.Name, f.Settings[k.Key] + (k.Unit.Length > 0 ? (k.Unit == "%" ? "" : " ") + k.Unit : ""))));
        return p;
    }

    Button Thumb(JournalEntry e, bool up)
    {
        var on = e.Good == up;
        var b = new Button
        {
            Content = new TextBlock { Text = up ? "\uE8E1" : "\uE8E0", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 16 },
            Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(6, 0, 0, 0), ToolTip = on ? "Take it back" : up ? "This one came out well" : "This one didn't",
            Foreground = on ? up ? Colors2.Green : Colors2.Red : Ink("TextFillColorSecondaryBrush"),
        };
        if (on) b.BorderBrush = b.Foreground;
        System.Windows.Automation.AutomationProperties.SetName(b, $"Thumb {(up ? "up" : "down")} for {e.Title}");
        b.Click += async (_, _) => await EditAsync(new JournalEdit(e.Id, on ? "none" : up ? "up" : "down"));
        return b;
    }

    async Task PictureAsync(JournalEntry e, bool first, Border into)
    {
        var key = e.Id + first;
        if (!_pictures.TryGetValue(key, out var img))
        {
            try
            {
                var bytes = App.Settings.IsClient ? await HubClient.JournalPictureAsync(e.Id, first) : await Task.Run(() => PrintJournal.Picture(e, first));
                if (bytes != null)
                    img = await Task.Run(() =>
                    {
                        var b = new BitmapImage();
                        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 448; b.StreamSource = new MemoryStream(bytes); b.EndInit(); b.Freeze();
                        return (ImageSource)b;
                    });
            }
            catch (Exception x) { Log.Warn("Journal: couldn't show a picture", x); }
            _pictures[key] = img;
        }
        if (img == null) return;
        into.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
        into.Child = null;
        into.Cursor = Cursors.Hand;
        into.ToolTip = "Open the picture";
        into.MouseLeftButtonUp += async (_, _) => await OpenPictureAsync(e, first);
    }

    async Task OpenPictureAsync(JournalEntry e, bool first)
    {
        try
        {
            if (await PictureFileAsync(e, first) is { } f) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true });
        }
        catch (Exception x) { _status.Text = "Couldn't open the picture: " + PlainError.Text(x); }
    }

    /// <summary>The picture as a file on this PC (a client fetches it from the server first).</summary>
    static async Task<string?> PictureFileAsync(JournalEntry e, bool first)
    {
        if ((first ? e.FirstLayerPicture : e.Picture) is not { } name) return null;
        var path = PrintJournal.PathOf(name);
        if (App.Settings.IsClient && !File.Exists(path))
        {
            if (await HubClient.JournalPictureAsync(e.Id, first) is not { } bytes) return null;
            Directory.CreateDirectory(PrintJournal.Folder);
            await File.WriteAllBytesAsync(path, bytes);
        }
        return File.Exists(path) ? path : null;
    }

    // ---- fix my print --------------------------------------------------------------------------------

    ContextMenu FixMenu(Button owner, JournalEntry e)
    {
        var menu = new ContextMenu { PlacementTarget = owner };
        var pick = new MenuItem { Header = "With a photo of it…" };
        pick.Click += async (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = "A photo of the print", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp;*.bmp|All files|*.*" };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true) await FixAsync(e, dlg.FileName);
        };
        menu.Items.Add(pick);
        if (e.Picture != null)
        {
            var cam = new MenuItem { Header = "With the camera's picture" };
            cam.Click += async (_, _) => await FixAsync(e, await PictureFileAsync(e, false));
            menu.Items.Add(cam);
        }
        return menu;
    }

    async Task FixAsync(JournalEntry e, string? photo)
    {
        try
        {
            var all = App.Settings.IsClient ? (await HubClient.JournalAsync(e.Filaments.MaxBy(f => f.Grams)?.Preset, null, 0, 200)).Entries : App.Journal.All;
            var prompt = await Task.Run(() => FixPrint.ForPanel(e, all, photo, e.Note));
            _status.Text = Window.GetWindow(this) is MainWindow main && main.AskClaude($"Fix my print: {e.Title}", prompt) ? "Claude is looking at it, on the right." : "Claude couldn't be asked. See the Claude panel.";
        }
        catch (Exception x) { _status.Text = "Couldn't ask Claude: " + PlainError.Text(x); }
    }

    async Task EditAsync(JournalEdit edit)
    {
        try { if (App.Settings.IsClient) await HubClient.EditJournalAsync(edit); else App.Journal.Edit(edit); }
        catch (Exception x) { _status.Text = "It wasn't saved: " + PlainError.Text(x); return; }
        Reload();
    }
}
