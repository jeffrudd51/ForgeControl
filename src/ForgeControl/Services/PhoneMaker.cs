using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ForgeControl.Views;

namespace ForgeControl.Services;

public sealed record PhoneMakeCard(string Kind, string Title, string About, string Picture);
public sealed record PhoneMakeGroup(string Heading, List<PhoneMakeCard> Makes);
public sealed record PhoneMakeOpen(string Kind);
/// <summary>Row: the row's number. Value: the choice's number, the slider's value, "true"/"false", the text, or anything for a button.</summary>
public sealed record PhoneMakeChange(int Row, string Value);
public sealed record PhoneMakeSet(string Id, List<PhoneMakeChange> Changes);
public sealed record PhoneMakeChoice(string Text, string? Color);
/// <summary>One row of the make's form. Type: pick, range, text, check, file, button or info. Setup: the printer, filament and process rows.</summary>
public sealed record PhoneMakeRow(int Row, string Label, string Type, bool Shown, bool Setup, bool Enabled, string Value, string? Tip = null,
                                  List<PhoneMakeChoice>? Choices = null, double Min = 0, double Max = 0, double Step = 0, string? Accept = null);
public sealed record PhoneMakeView(string Id, string Kind, string Title, string About, List<PhoneMakeRow> Rows, int Picture, string Note, string Warning,
                                   string Status, bool Drawing, bool Slicing, string? Missing);

/// <summary>
/// Make something from the phone. Each make is the PC's own window (<see cref="GeneratorWindow"/>), never shown: the phone
/// gets its rows and its picture, and sends back what was changed. So the phone has every make the PC has, with the same
/// choices, and a new one needs nothing here. The sliced plate is saved and printed the way the Slice tab does it.
/// Everything but saving a file runs on the UI thread.
/// </summary>
public static class PhoneMaker
{
    const int MostOpen = 6;
    static readonly TimeSpan Keep = TimeSpan.FromHours(3);
    static readonly string[] Pictures = [".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif"];

    sealed class Open
    {
        public required string Id;
        public required GeneratorKind Kind;
        public required GeneratorWindow Window;
        public string? Pick;          // the file the next "Choose…" gets
        public DateTime Used = DateTime.UtcNow;
    }

    static readonly List<Open> All = new();
    static string Folder => Path.Combine(AppSettings.LocalFolder, "phone-make");

    public static List<PhoneMakeGroup> Groups() =>
        MakeWindow.Groups.Select(g => new PhoneMakeGroup(g.Heading, g.Makes.Select(m => new PhoneMakeCard(m.Kind.ToString(), m.Title, m.About, m.Picture)).ToList())).ToList();

    /// <summary>A card's picture (part of the app, not data), or null.</summary>
    public static byte[]? Card(string name)
    {
        if (!MakeWindow.Groups.SelectMany(g => g.Makes).Any(m => m.Picture == name)) return null;
        using var s = Application.GetResourceStream(new Uri($"pack://application:,,,/ForgeControl;component/Assets/{name}")).Stream;
        using var to = new MemoryStream();
        s.CopyTo(to);
        return to.ToArray();
    }

    /// <summary>Opens a make. The oldest ones nobody is slicing close.</summary>
    public static PhoneMakeView Start(string kind)
    {
        if (MakeWindow.Groups.SelectMany(g => g.Makes).FirstOrDefault(m => m.Kind.ToString() == kind) is not { } make)
            throw new InvalidOperationException("The server can't make that.");
        foreach (var old in All.Where(o => !o.Window.Slicing).OrderByDescending(o => o.Used).Where((o, i) => i >= MostOpen - 1 || o.Used < DateTime.UtcNow - Keep).ToList())
        {
            All.Remove(old);
            old.Window.Close();
        }
        // WPF makes the first window ever built the app's main one: this one must not be.
        var main = Application.Current.MainWindow;
        Open? open = null;
        var window = new GeneratorWindow(make.Kind, _ => open?.Pick);
        if (main == null && ReferenceEquals(Application.Current.MainWindow, window)) Application.Current.MainWindow = null;
        open = new Open { Id = Guid.NewGuid().ToString("N"), Kind = make.Kind, Window = window };
        All.Add(open);
        return View(open);
    }

    static Open Find(string id)
    {
        var o = All.FirstOrDefault(x => x.Id == id) ?? throw new KeyNotFoundException("This was open too long ago. Open it again.");
        o.Used = DateTime.UtcNow;
        return o;
    }

    public static PhoneMakeView View(string id) => View(Find(id));
    public static byte[]? Picture(string id) => Find(id).Window.PicturePng;

    static PhoneMakeView View(Open o)
    {
        var w = o.Window;
        return new(o.Id, o.Kind.ToString(), w.Title, w.About, Rows(o), w.PictureRev, w.PictureNote, w.Warning, w.WorkStatus, w.Drawing, w.Slicing, w.Missing);
    }

    /// <summary>The rows with their control: the label is in the first column, the control in the second.</summary>
    static IEnumerable<(int Row, TextBlock Label, FrameworkElement Control)> Controls(GeneratorWindow w)
    {
        var all = w.Rows.Children.OfType<FrameworkElement>().GroupBy(Grid.GetRow).OrderBy(g => g.Key);
        foreach (var g in all)
            if (g.FirstOrDefault(e => Grid.GetColumn(e) == 0) is TextBlock label && g.FirstOrDefault(e => Grid.GetColumn(e) == 1) is { } control)
                yield return (g.Key, label, control);
    }

    static List<PhoneMakeRow> Rows(Open o)
    {
        var rows = new List<PhoneMakeRow>();
        foreach (var (n, label, c) in Controls(o.Window))
        {
            var row = new PhoneMakeRow(n, label.Text, "info", c.Visibility == Visibility.Visible, n < o.Window.SetupRows, c.IsEnabled, "", c.ToolTip as string);
            switch (c)
            {
                case ComboBox box:
                    rows.Add(row with { Type = "pick", Value = box.SelectedIndex.ToString(), Tip = null, Choices = box.Items.OfType<ComboBoxItem>().Select(Choice).ToList() });
                    break;
                case TextBox text: rows.Add(row with { Type = "text", Value = text.Text }); break;
                case CheckBox check: rows.Add(row with { Type = "check", Label = Text(check.Content), Value = check.IsChecked == true ? "true" : "false" }); break;
                case Button button: rows.Add(row with { Type = "button", Label = Text(button.Content) }); break;
                case TextBlock info: rows.Add(row with { Value = info.Text }); break;
                case DockPanel dock when dock.Children.OfType<Slider>().FirstOrDefault() is { } s:
                    // The words beside the slider ("35 mm") show how it is written: the phone writes it the same way.
                    rows.Add(row with { Type = "range", Value = s.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture), Min = s.Minimum, Max = s.Maximum,
                                        Step = s.TickFrequency, Tip = dock.Children.OfType<TextBlock>().FirstOrDefault()?.Text });
                    break;
                case DockPanel dock when dock.Children.OfType<Button>().Any():
                    rows.Add(row with { Type = "file", Value = dock.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "", Accept = o.Kind == GeneratorKind.Words ? ".stl" : "image/*" });
                    break;
                case Panel panel:
                    var said = string.Join(" ", panel.Children.OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible && t.Inlines.OfType<System.Windows.Documents.Hyperlink>().FirstOrDefault() == null).Select(t => t.Text));
                    rows.Add(row with { Value = said, Shown = row.Shown && said.Length > 0 });
                    break;
            }
        }
        return rows;
    }

    static string Text(object? content) => content switch { string s => s, TextBlock t => t.Text, _ => "" };

    static PhoneMakeChoice Choice(ComboBoxItem item) => item.Content switch
    {
        // A toolhead: the spool's color, then its name.
        Panel p => new(string.Join(" ", p.Children.OfType<TextBlock>().Select(t => t.Text)),
                       p.Children.OfType<System.Windows.Shapes.Ellipse>().FirstOrDefault()?.Fill is SolidColorBrush { Color.A: > 0 } b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : null),
        var c => new(Text(c), null),
    };

    public static PhoneMakeView Set(PhoneMakeSet r)
    {
        var o = Find(r.Id);
        if (o.Window.Slicing) throw new InvalidOperationException("It's being sliced. Wait for it, or stop it in the Slice tab.");
        foreach (var change in r.Changes) Put(Controls(o.Window).FirstOrDefault(x => x.Row == change.Row).Control, change.Value ?? "");
        return View(o);
    }

    static void Put(FrameworkElement? control, string value)
    {
        if (control is not { IsEnabled: true, Visibility: Visibility.Visible }) return;
        switch (control)
        {
            case ComboBox box when int.TryParse(value, out var i) && i >= 0 && i < box.Items.Count: box.SelectedIndex = i; break;
            case TextBox text: text.Text = value.Length > 500 ? value[..500] : value; break;
            case CheckBox check:
                check.IsChecked = value == "true";
                check.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, check));
                break;
            case Button button: button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button)); break;
            case DockPanel dock when dock.Children.OfType<Slider>().FirstOrDefault() is { } s:
                if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
                {
                    // Onto the slider's own steps, as dragging it does.
                    if (s.TickFrequency > 0) v = s.Minimum + Math.Round((v - s.Minimum) / s.TickFrequency) * s.TickFrequency;
                    s.Value = Math.Clamp(Math.Round(v, 6), s.Minimum, s.Maximum);
                }
                break;
        }
    }

    /// <summary>Keeps a photo or model from the phone, off the UI thread, and gives its path. Older ones go after two days.</summary>
    public static async Task<string> SaveAsync(string? name, Stream body, CancellationToken ct)
    {
        name = Path.GetFileName((name ?? "").Trim());
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (name.Length is 0 or > 120 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new InvalidOperationException("That file's name can't be used.");
        if (ext != ".stl" && !Pictures.Contains(ext)) throw new InvalidOperationException("Pick a picture, or an STL for words on a model.");
        Directory.CreateDirectory(Folder);
        foreach (var d in Directory.EnumerateDirectories(Folder))
            try { if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true); } catch { }
        var dir = Path.Combine(Folder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        try
        {
            await using (var to = File.Create(path))
            {
                var buffer = new byte[81920];
                long total = 0, most = ext == ".stl" ? 300_000_000 : 30_000_000;
                for (int n; (n = await body.ReadAsync(buffer, ct)) > 0;)
                {
                    if ((total += n) > most) throw new InvalidOperationException("That file is too big.");
                    await to.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            if (ext != ".stl")
                try { await Task.Run(() => Lithophane.Load(path), ct); }
                catch (Exception e) when (e is not OperationCanceledException) { throw new InvalidOperationException("That photo couldn't be read. Take it again."); }
        }
        catch { try { Directory.Delete(dir, true); } catch { } throw; }
        return path;
    }

    /// <summary>Gives a row's Choose… button the file the phone sent.</summary>
    public static PhoneMakeView Use(string id, int row, string path)
    {
        var o = Find(id);
        if (o.Window.Slicing) throw new InvalidOperationException("It's being sliced. Wait for it, or stop it in the Slice tab.");
        if (Controls(o.Window).FirstOrDefault(x => x.Row == row).Control is not DockPanel dock || dock.Children.OfType<Button>().FirstOrDefault() is not { } button)
            throw new InvalidOperationException("There's nothing to choose a file for.");
        if (o.Kind == GeneratorKind.Words != path.EndsWith(".stl", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(o.Kind == GeneratorKind.Words ? "Pick an STL file." : "Pick a picture.");
        o.Pick = path;
        try { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button)); }
        finally { o.Pick = null; }
        return View(o);
    }

    /// <summary>Slices it; the Slice tab shows how far it is and saves it. Null, or why it can't start.</summary>
    public static string? Slice(string id, string? who)
    {
        var w = Find(id).Window;
        if (w.Slicing) return "It's being sliced already.";
        if (w.Missing is { } why) return why;
        return PhoneSlicer.StartMade(w.MakeTitle, w.PrinterName, w.ProcessName, who, w.MakeForPhoneAsync);
    }
}
