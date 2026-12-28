using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace ForgeControl.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => execute();
}

/// <summary>Null-safe readers for Moonraker JSON.</summary>
static class J
{
    public static double? Num(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    public static string? Str(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static bool Bool(JsonNode? n) =>
        n is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<double>(out var d) && d != 0);

    public static JsonNode? At(JsonNode? array, int i) =>
        array is JsonArray a && i >= 0 && i < a.Count ? a[i] : null;
}

static class Colors2
{
    static readonly Dictionary<string, SolidColorBrush> Cache = new();

    public static SolidColorBrush Brush(byte r, byte g, byte b)
    {
        var key = $"{r:X2}{g:X2}{b:X2}";
        if (Cache.TryGetValue(key, out var br)) return br;
        br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return Cache[key] = br;
    }

    /// <summary>"8AD8ED", "#8AD8ED" or "8AD8EDFF" (RGBA).</summary>
    public static SolidColorBrush? FromHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        hex = hex.Trim().TrimStart('#');
        if (hex.Length is not (6 or 8)) return null;
        if (!uint.TryParse(hex[..6], NumberStyles.HexNumber, null, out var rgb)) return null;
        return Brush((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    public static SolidColorBrush? FromRgbArray(JsonNode? n)
    {
        if (n is not JsonArray { Count: >= 3 } a) return null;
        byte C(int i) => (byte)Math.Clamp(J.Num(a[i]) ?? 0, 0, 255);
        return Brush(C(0), C(1), C(2));
    }

    // Lettering colors: darker on the light look, so they still read there.
    static SolidColorBrush Of(Color c) => Brush(c.R, c.G, c.B);
    public static SolidColorBrush Green => Of(Services.Look.Now.Good);
    public static SolidColorBrush Amber => Of(Services.Look.Now.Warn);
    public static SolidColorBrush Red => Of(Services.Look.Now.Bad);
    public static SolidColorBrush Blue => Services.Look.IsDark ? Brush(0x9D, 0xB8, 0xC4) : Brush(0x35, 0x5A, 0x6B);
    public static SolidColorBrush Gray => Of(Services.Look.Now.Faint);
}

static class Fmt
{
    public static string Temp(double? t) => t is { } v ? $"{v:0}°" : "—";

    public static string Duration(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return "—";
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m";
        return "<1m";
    }
}

/// <summary>Card width → number of columns: ConverterParameter "minWidth:wideCols:narrowCols".</summary>
public sealed class WidthToColumnsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "560:4:2").Split(':');
        var min = double.Parse(parts[0], CultureInfo.InvariantCulture);
        return value is double w && w >= min ? int.Parse(parts[1]) : int.Parse(parts[2]);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Card width → a size: ConverterParameter "minWidth:wideSize:narrowSize".</summary>
public sealed class WidthToSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "560:60:44").Split(':').Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        return value is double w && w >= parts[0] ? parts[1] : parts[2];
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Card width → shown or not: ConverterParameter "minWidth:wide" (shown when at least that wide) or "minWidth:narrow".</summary>
public sealed class WidthToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "520:wide").Split(':');
        var wide = value is double w && w >= double.Parse(parts[0], CultureInfo.InvariantCulture);
        return wide == (parts[1] == "wide") ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Shown while the value is null: a placeholder behind a picture that hasn't loaded or doesn't exist.</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value == null) != (parameter as string == "not") ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Shown when the text isn't empty; ConverterParameter "empty" turns it around (a placeholder hint).</summary>
public sealed class NonEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is string s && s.Length > 0) != (parameter as string == "empty") ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
