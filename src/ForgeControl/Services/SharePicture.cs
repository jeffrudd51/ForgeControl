using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>What goes into a share picture: a finished print's details and the model's picture (used when there's no photo of the print).</summary>
public sealed record SharePrint(string Name, string Printer, double Seconds, double Grams, IReadOnlyList<string> Colours, byte[]? ModelPicture = null);

/// <summary>The tick boxes: what to leave out of the share picture.</summary>
public sealed record ShareTicks(bool Name = true, bool Printer = true, bool PrintTime = true, bool Filament = true, bool Colours = true)
{
    public static readonly ShareTicks All = new();
}

/// <summary>What a share picture shows: which picture ("photo", "model" or "none"), its name lines, info rows and colour dots.</summary>
public sealed record ShareContent(string Picture, IReadOnlyList<string> NameLines, IReadOnlyList<(string Label, string Value)> Rows, IReadOnlyList<string> Colours);

/// <summary>
/// A share picture (Job 22): one 1080 × 1350 PNG with the print's photo (or the model's picture when there's none), its
/// name, printer, print time, filament used and colours as dots. Nothing is uploaded, and no PC name, address, cost or
/// file path goes in it.
/// </summary>
public static class SharePicture
{
    public const int Width = 1080, Height = 1350;
    const double Margin = 64, InnerWidth = Width - 2 * Margin;
    const double PictureTop = 44, PictureHeight = 700;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A plate's details for the picture: its last print (printer, time, filament) or the slice's estimate, and its picture.</summary>
    public static SharePrint InfoFor(ProjectInfo p, int plate)
    {
        if (plate < 0 || plate >= p.Plates.Count) plate = p.Plates.Count > 0 ? 0 : -1;
        var pl = plate >= 0 ? p.Plates[plate] : null;
        var last = p.History.Where(h => h.Plate == plate).OrderByDescending(h => h.Date).FirstOrDefault();
        var printer = last?.Printer is { Length: > 0 } recorded ? App.Settings.CurrentPrinterName(recorded) : "";
        var seconds = last is { PrintSeconds: > 0 } ? last.PrintSeconds : pl?.EstimatedSeconds ?? 0;
        var mm = last?.FilamentMm ?? 0;
        var grams = mm > 0 ? mm * 0.00298 : Costing.Grams(pl);
        var colours = (pl?.Filaments ?? new()).Select(f => f.Color).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        byte[]? picture = null;
        try
        {
            if (pl != null && File.Exists(p.PlateThumbnail(plate))) picture = File.ReadAllBytes(p.PlateThumbnail(plate));
        }
        catch { }
        return new SharePrint(p.Title, printer, seconds, grams, colours, picture);
    }

    /// <summary>What the picture shows for these details, photo (the print's photo, when there is one) and tick boxes.</summary>
    public static ShareContent ContentFor(SharePrint info, byte[]? photo, ShareTicks ticks) => TextMesh.OnSta(() =>
    {
        var picture = photo != null ? "photo" : info.ModelPicture is { Length: > 0 } ? "model" : "none";
        var nameLines = ticks.Name ? FitName(info.Name, InnerWidth, out _) : new List<string>();
        var rows = new List<(string Label, string Value)>();
        if (ticks.Printer && info.Printer.Trim().Length > 0) rows.Add(("Printer", info.Printer.Trim()));
        if (ticks.PrintTime && info.Seconds > 0) rows.Add(("Print time", Duration(info.Seconds)));
        if (ticks.Filament && info.Grams > 0) rows.Add(("Filament used", $"{info.Grams.ToString("0", Inv)} g"));
        var colours = ticks.Colours ? info.Colours.Where(c => ParseColour(c) != null).ToList() : new List<string>();
        return new ShareContent(picture, nameLines, rows, colours);
    });

    /// <summary>The PNG bytes, 1080 × 1350: the photo (or the model's picture, or a plain box when there's neither), then what's ticked.</summary>
    public static byte[] Render(SharePrint info, byte[]? photo, ShareTicks ticks) => TextMesh.OnSta(() =>
    {
        var content = ContentFor(info, photo, ticks);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x17, 0x1B, 0x1D), Color.FromRgb(0x23, 0x28, 0x2B), new Point(0, 0), new Point(0, 1)), null,
                             new Rect(0, 0, Width, Height));
            // The picture: the print's photo or the model's picture, cropped to fill; a plain box when there's none.
            var box = new Rect(Margin, PictureTop, InnerWidth, PictureHeight);
            var pic = Decode(content.Picture == "photo" ? photo : info.ModelPicture);
            dc.PushClip(new RectangleGeometry(box, 26, 26));
            if (pic != null)
            {
                var scale = Math.Max(box.Width / pic.PixelWidth, box.Height / pic.PixelHeight);
                var w = pic.PixelWidth * scale;
                var h = pic.PixelHeight * scale;
                dc.DrawImage(pic, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
            }
            else
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x42, 0x47, 0x4A), Color.FromRgb(0x2B, 0x31, 0x34), new Point(0, 0), new Point(1, 1)), null, box);
                var mark = Text("ForgeControl", 34, FontWeights.SemiBold, Color.FromRgb(0x8F, 0x94, 0x8F));
                dc.DrawText(mark, new Point(box.X + (box.Width - mark.Width) / 2, box.Y + (box.Height - mark.Height) / 2));
            }
            dc.Pop();

            var y = PictureTop + PictureHeight + 42;
            if (content.NameLines.Count > 0)
            {
                FitName(info.Name, InnerWidth, out var size);
                foreach (var line in content.NameLines)
                {
                    var t = Text(line, size, FontWeights.Bold, Color.FromRgb(0xEE, 0xEA, 0xE0));
                    dc.DrawText(t, new Point(Margin, y));
                    y += t.Height * 0.94;
                }
                y += 18;
            }

            foreach (var (label, value) in content.Rows)
            {
                var l = Text(label, 28, FontWeights.Normal, Color.FromRgb(0xA9, 0xAC, 0xA6));
                var v = Text(value, 31, FontWeights.SemiBold, Color.FromRgb(0xEE, 0xEA, 0xE0));
                dc.DrawText(l, new Point(Margin, y + 3));
                dc.DrawText(v, new Point(Margin + 250, y));
                y += 56;
            }

            if (content.Colours.Count > 0)
            {
                y += 8;
                var l = Text("Colors", 28, FontWeights.Normal, Color.FromRgb(0xA9, 0xAC, 0xA6));
                dc.DrawText(l, new Point(Margin, y + 13));
                var x = Margin + 250;
                foreach (var hex in content.Colours.Take(12))
                {
                    if (ParseColour(hex) is not { } c) continue;
                    var dot = new Point(x + 20, y + 28);
                    dc.DrawEllipse(new SolidColorBrush(c), new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xC8, 0xD0, 0xDA)), 2), dot, 20, 20);
                    x += 56;
                }
            }

            var foot = Text("Made with ForgeControl", 24, FontWeights.Normal, Color.FromRgb(0x8F, 0x94, 0x8F));
            dc.DrawText(foot, new Point(Margin, Height - Margin + 16 - foot.Height));
        }
        var bmp = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    });

    /// <summary>"3 h 05 min", "13 min", "45 s".</summary>
    public static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours} h {t.Minutes:00} min";
        return t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min" : $"{Math.Max(0, (int)Math.Round(t.TotalSeconds))} s";
    }

    public static string FileName(ProjectInfo p, int plate)
    {
        var name = ProjectStore.SafeName(p.Plates.Count > 1 && plate >= 0 && plate < p.Plates.Count ? $"{p.Title} - Plate {plate + 1}" : p.Title).Replace('_', ' ');
        return name + " - ForgeControl.png";
    }

    /// <summary>A long name wraps onto up to two lines, shrinking the type to fit; when it still won't fit, the last line ends in "…".</summary>
    public static List<string> FitName(string name, double maxWidth, out double size)
    {
        var text = string.Join(" ", (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        for (size = 62; size >= 26; size -= 4)
        {
            var lines = Wrap(text, size, maxWidth);
            if (lines.Count <= 2) return lines;
            if (size <= 30)
            {
                var kept = lines.Take(2).ToList();
                while (kept.Count > 0 && Measure(kept[^1] + "…", size, FontWeights.Bold).Width > maxWidth) kept[^1] = kept[^1].Length > 1 ? kept[^1][..^1].TrimEnd() : "";
                if (kept.Count > 0 && kept[^1].Length > 0) kept[^1] += "…";
                return kept.Where(l => l.Length > 0).ToList();
            }
        }
        return new List<string> { text };
    }

    static List<string> Wrap(string text, double size, double maxWidth)
    {
        var lines = new List<string>();
        if (text.Length == 0) return lines;
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var w = word;
            while (w.Length > 0)
            {
                var candidate = line.Length == 0 ? w : line + " " + w;
                if (Measure(candidate, size, FontWeights.Bold).Width <= maxWidth) { line = candidate; break; }
                if (line.Length > 0) { lines.Add(line); line = ""; continue; }
                // A single word wider than the line: split it.
                var cut = w.Length;
                while (cut > 1 && Measure(w[..cut], size, FontWeights.Bold).Width > maxWidth) cut--;
                lines.Add(w[..cut]);
                w = w[cut..];
            }
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    static FormattedText Measure(string text, double size, FontWeight weight) =>
        new(text, Inv, FlowDirection.LeftToRight, new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.White, 1.0);

    static FormattedText Text(string text, double size, FontWeight weight, Color colour) =>
        new(text, Inv, FlowDirection.LeftToRight, new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size,
            new SolidColorBrush(colour), 1.0);

    static BitmapSource? Decode(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(bytes);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    /// <summary>"#RRGGBB" or "#AARRGGBB" (with or without the #, or "RRGGBBAA" from the slicer) → a colour, or null.</summary>
    public static Color? ParseColour(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var h = hex.Trim().TrimStart('#');
        try
        {
            if (h.Length == 6 && uint.TryParse(h, NumberStyles.HexNumber, Inv, out var rgb))
                return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            if (h.Length == 8 && uint.TryParse(h, NumberStyles.HexNumber, Inv, out var argb))
                return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }
        catch { }
        return null;
    }
}
