using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using ForgeControl.Views;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>What the phone asks to be made. Kind: "sign", "keyring" or "tray". Photo: the name /photo gave back (tray).</summary>
public sealed record PhoneMakeSpec(string Kind, string? Line1 = null, string? Line2 = null, string? Font = null, double Size = 0, string? Shape = null,
                                   int Colors = 2, string? Use = null, string? Photo = null, string? Paper = null, double Pick = 50, double Room = 0.8,
                                   double Deep = 15, bool Bin = true, bool Notches = true, string? Printer = null, string? Process = null,
                                   List<PhoneMakeColor>? Filaments = null);
public sealed record PhoneMakeColor(int Head, string Preset);
public sealed record PhoneMakePreview(string Picture, string Note, int Filaments);
public sealed record PhoneMakeOptions(List<string> Fonts, List<string[]> Papers, PhoneSliceOptions Slice, string Process);

/// <summary>
/// Make something from the phone: a name sign, a keyring or a tool holder, built by the same code as on the PC, seen on
/// the phone as it changes, then sliced here. The sliced plate is saved and printed the way the phone's Slice tab does it.
/// </summary>
public static class PhoneMaker
{
    static readonly string[] Fonts = ["Segoe UI", "Bahnschrift", "Arial Black", "Arial Rounded MT Bold", "Cooper Black", "Georgia", "Impact", "Segoe Script", "Brush Script MT", "Lucida Handwriting", "Ink Free", "Comic Sans MS"];
    static readonly Lazy<List<string>> Installed = new(() =>
    {
        var here = System.Windows.Media.Fonts.SystemFontFamilies.SelectMany(f => f.FamilyNames.Values.Append(f.Source)
            .Concat(f.FamilyTypefaces.SelectMany(t => t.AdjustedFaceNames.Values.Select(n => $"{f.Source} {n}")))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Fonts.Where(here.Contains).ToList();
    });

    static string PhotoFolder => Path.Combine(AppSettings.LocalFolder, "phone-make");
    static readonly Lock Gate = new();
    static (string Key, ToolTray.Tool Tool)? _tool;

    public static async Task<PhoneMakeOptions> OptionsAsync()
    {
        var slice = await PhoneSlicer.OptionsAsync();
        return new(Installed.Value, ToolTray.Papers.Select(p => new[] { p.Tag, p.Text }).ToList(), slice,
                   MakeChoices.FirstProcess(GeneratorKind.NameSign, slice.Processes, null));
    }

    /// <summary>Keeps the tool's photo and gives its name. Older ones go after two days.</summary>
    public static async Task<string> PhotoAsync(Stream body, CancellationToken ct)
    {
        Directory.CreateDirectory(PhotoFolder);
        foreach (var f in Directory.EnumerateFiles(PhotoFolder))
            try { if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2)) File.Delete(f); } catch { }
        var name = Guid.NewGuid().ToString("N") + ".jpg";
        var path = Path.Combine(PhotoFolder, name);
        try
        {
            await using (var to = File.Create(path))
            {
                var buffer = new byte[81920];
                long total = 0;
                for (int n; (n = await body.ReadAsync(buffer, ct)) > 0;)
                {
                    if ((total += n) > 25_000_000) throw new InvalidOperationException("That photo is too big.");
                    await to.WriteAsync(buffer.AsMemory(0, n), ct);
                }
            }
            try { await Task.Run(() => Lithophane.Load(path), ct); }
            catch (Exception e) when (e is not OperationCanceledException) { throw new InvalidOperationException("That photo couldn't be read. Take it again."); }
        }
        catch { try { File.Delete(path); } catch { } throw; }
        return name;
    }

    /// <summary>The parts, and how many filaments they take. Off the UI thread: it can take a second or two.</summary>
    public static (List<GeneratedPart> Parts, string Note, int Filaments) Build(PhoneMakeSpec s)
    {
        var font = Installed.Value.Contains(s.Font ?? "") ? s.Font! : Installed.Value.FirstOrDefault() ?? "Segoe UI";
        string Words(string? t, int most) => (t ?? "").Trim() is var w && w.Length > most ? w[..most] : w;
        static double In(double v, double low, double high, double usual) => double.IsFinite(v) && v > 0 ? Math.Clamp(v, low, high) : usual;
        switch (s.Kind)
        {
            case "sign":
            {
                var colors = Math.Clamp(s.Colors, 2, 3);
                var made = Signs.Make(new(null, 0, Words(s.Line1, 24), Words(s.Line2, 32), font, In(s.Size, 12, 100, 35), "follow", 7, Thick: 4, Raise: 4, Colors: colors,
                    Middle: colors == 3, Foot: s.Use == "desk",
                    Behind: s.Use switch { "wall" => Signs.Back.Screws, "magnets" => Signs.Back.BigMagnets, _ => Signs.Back.Plain }));
                return (made.Parts, made.Note, Filaments(made.Parts));
            }
            case "keyring":
            {
                var shape = s.Shape is "rounded" or "pill" or "round" or "heart" or "follow" ? s.Shape : "rounded";
                if (s.Colors <= 1 && shape == "rounded")
                {
                    if (Words(s.Line1, 16).Length == 0) throw new InvalidOperationException("Type the words.");
                    return (Makers.Keyring(Words(s.Line1, 16), font, In(s.Size, 4, 18, 10)), "", 1);
                }
                var made = Signs.Make(new(null, 0, Words(s.Line1, 16), "", font, In(s.Size, 4, 18, 10), shape, shape == "follow" ? 2.4 : 5,
                    Loop: true, Thick: 2.4, Colors: Math.Clamp(s.Colors, 1, 2)));
                return (made.Parts, made.Note, Filaments(made.Parts));
            }
            case "tray":
            {
                if (s.Photo is not { } name || !Regex.IsMatch(name, @"^[0-9a-f]{32}\.jpg$")) throw new InvalidOperationException("Take the photo first.");
                var paper = ToolTray.Papers.Any(p => p.Tag == s.Paper) ? s.Paper! : "letter";
                var pick = double.IsFinite(s.Pick) ? Math.Clamp(s.Pick, 0, 100) : 50;
                var key = $"{name}|{paper}|{pick}";
                ToolTray.Tool tool;
                lock (Gate)
                {
                    // Reading the photo is the slow part: a new depth or gap doesn't read it again.
                    if (_tool is not { } t || t.Key != key) _tool = (key, ToolTray.Read(Path.Combine(PhotoFolder, name), paper, pick));
                    tool = _tool.Value.Tool;
                }
                var (parts, note) = ToolTray.Make(tool, new(double.IsFinite(s.Room) ? Math.Clamp(s.Room, 0, 3) : 0.8, In(s.Deep, 4, 60, 15), s.Bin, s.Notches));
                return (parts, note, Filaments(parts));
            }
            default: throw new InvalidOperationException("The phone can't make that.");
        }
    }

    static int Filaments(List<GeneratedPart> parts) => parts.Count == 0 ? 1 : parts.Max(p => p.Filament);

    static string Title(PhoneMakeSpec s) => s.Kind switch
    {
        "sign" => $"Name sign {s.Line1?.Trim()}".TrimEnd(),
        "keyring" => $"Keyring {s.Line1?.Trim()}".TrimEnd(),
        _ => "Tool holder",
    };

    /// <summary>The colors of the spools picked, filament 1 first; the usual look where nothing is loaded. UI thread.</summary>
    public static List<Color> Colors(PhoneMakeSpec s, PrinterViewModel? p) =>
        Enumerable.Range(0, 4).Select(i =>
        {
            if (p != null && s.Filaments?.ElementAtOrDefault(i) is { Head: >= 0 } f && FilamentCheck.LoadedFor(p, f.Head).Color is SolidColorBrush b) return b.Color;
            var c = Signs.Usual[i];
            return s.Kind == "tray" && i == 0 ? Color.FromRgb(0x5A, 0x66, 0x75) : Color.FromRgb(c.R, c.G, c.B);
        }).ToList();

    public static PhoneMakePreview Preview(PhoneMakeSpec s, List<Color> colors)
    {
        var (parts, note, n) = Build(s);
        return new("data:image/png;base64," + Convert.ToBase64String(Generators.Preview(parts, colors)), note, n);
    }

    /// <summary>Slices it; the Slice tab shows how far it is and saves it. Null, or why it can't start. UI thread.</summary>
    public static string? Start(PhoneMakeSpec s, PrinterViewModel? p, string? who)
    {
        if (p == null) return "Pick a printer.";
        if (SlicerProfiles.Exe is null) return $"{SlicerProfiles.SlicerName} isn't set up on the server.";
        if (string.IsNullOrWhiteSpace(s.Process)) return "Pick a print profile.";
        var heads = Math.Max(1, p.Tools.Count);
        var fils = s.Filaments ?? new();
        if (fils.Count is 0 or > 4 || fils.Any(f => f.Head < 0 || f.Head >= heads || string.IsNullOrWhiteSpace(f.Preset))) return "Pick a toolhead for each color.";
        if (fils.Select(f => f.Head).Distinct().Count() != fils.Count) return "Two colors can't print from the same toolhead.";
        foreach (var f in fils)
        {
            var l = FilamentCheck.LoadedFor(p, f.Head);
            if (l.Empty) return $"T{f.Head} has no filament loaded.";
            if (ProjectConverter.MaterialOf(l.Type) != ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(f.Preset)))
                return $"T{f.Head} has {l.Type} loaded, but {SlicerProfiles.Pretty(f.Preset)} is {SlicerProfiles.FilamentType(f.Preset)}.";
        }
        string machine;
        try { machine = Calibration.MachineFor(p); } catch (Exception e) { return e.Message; }
        var (colors, nozzles, toolCount, title) = (Colors(s, p), NozzleSetup.Of(p), p.Tools.Count, Title(s));
        return PhoneSlicer.StartMade(title, p.Name, s.Process, who, async (status, ct) =>
        {
            var (parts, _, n) = await Task.Run(() => Build(s), ct);
            if (n > fils.Count) throw new InvalidOperationException($"This takes {n} colors: pick a toolhead for each.");
            var use = fils.Take(n).ToList();
            return await Generators.SliceAsync(title, parts, machine, s.Process, use.Select(f => f.Preset).ToList(), use.Select(f => f.Head).ToList(),
                                               toolCount, null, status, ct, colors, use.Select((_, i) => $"#{colors[i].R:X2}{colors[i].G:X2}{colors[i].B:X2}").ToList(), nozzles);
        });
    }
}
