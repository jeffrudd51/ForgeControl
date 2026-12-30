using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl's own look, dark or light: one small palette laid over the Fluent theme's brushes, so every control and
/// window gets it without a style of its own. <see cref="Apply"/> sets the theme and puts the palette on top; a high
/// contrast Windows keeps its own colors.
/// </summary>
public static class Look
{
    public const string System = "system", Light = "light", Dark = "dark";

    /// <summary>The colors everything is drawn with. "Line" separates, "Edge" outlines a control.</summary>
    public sealed record Palette(Color Ground, Color Top, Color Card, Color Raised, Color Line, Color Edge, Color Text, Color Dim,
        Color Faint, Color OnText, Color Pick, Color Warn, Color Bad, Color Good, Color Flange, Color FlangeEdge, Color Hub, Color Hole);

    public static readonly Palette DarkColors = new(
        Ground: C(0x171B1D), Top: C(0x191D1F), Card: C(0x23282B), Raised: C(0x2B3134), Line: C(0x3A4144), Edge: C(0x6B716F),
        Text: C(0xEEEAE0), Dim: C(0xA9ACA6), Faint: C(0x8F948F), OnText: C(0x191D1F), Pick: C(0x4A5458),
        Warn: C(0xE9B949), Bad: C(0xFF7B72), Good: C(0x7CC594),
        Flange: C(0x363F42), FlangeEdge: C(0x7A8488), Hub: C(0x50595D), Hole: C(0x14181A));

    public static readonly Palette LightColors = new(
        Ground: C(0xDDE1E0), Top: C(0xEDEFEE), Card: C(0xF7F8F7), Raised: C(0xFFFFFF), Line: C(0xC6CCCA), Edge: C(0x838B89),
        Text: C(0x1D2224), Dim: C(0x525B5D), Faint: C(0x646D6F), OnText: C(0xF7F8F7), Pick: C(0xC3CCCB),
        Warn: C(0x8A5A00), Bad: C(0xB3261E), Good: C(0x1F7040),
        Flange: C(0x363F42), FlangeEdge: C(0x7A8488), Hub: C(0x50595D), Hole: C(0x14181A));

    /// <summary>The dark look is showing.</summary>
    public static bool IsDark { get; private set; } = true;
    public static Palette Now => IsDark ? DarkColors : LightColors;

    /// <summary>The look was switched: anything holding on to a color should ask for it again.</summary>
    public static event Action? Changed;

    static string _mode = System;
    static ResourceDictionary? _ours;
    static ResourceDictionary? _flat;   // our keys alone, while Windows' high contrast keeps the theme's own
    static bool _watching;

    static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>What a saved setting means now: Windows' own choice for "system" or anything unknown.</summary>
    public static bool WantsDark(string? mode, bool windowsDark) => mode switch { Light => false, Dark => true, _ => windowsDark };

    public static void Apply(string? mode)
    {
        var app = Application.Current;
        _mode = mode is Light or Dark ? mode : System;
        if (!_watching)
        {
            _watching = true;
            // Windows switched between light and dark (or high contrast) while ForgeControl is open.
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (e.Category is not (Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color
                    or Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.VisualStyle)) return;
                app.Dispatcher.BeginInvoke(() =>
                {
                    if (SystemParameters.HighContrast != (_ours == null) || WantsDark(_mode, WindowsDark()) != IsDark) Apply(_mode);
                });
            };
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => TitleBar((Window)s)));
        }

        if (_ours != null) app.Resources.MergedDictionaries.Remove(_ours);
        if (_flat != null) app.Resources.MergedDictionaries.Remove(_flat);
        _ours = _flat = null;
        IsDark = WantsDark(_mode, WindowsDark());
        if (SystemParameters.HighContrast)
        {
            app.ThemeMode = ThemeMode.System;
            _flat = OwnKeys(new ResourceDictionary());
            app.Resources.MergedDictionaries.Add(_flat);
            foreach (Window w in app.Windows) TitleBar(w);
            Changed?.Invoke();
            return;
        }
        app.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
        _ours = OwnKeys(Recolored(app.Resources));
        app.Resources.MergedDictionaries.Add(_ours);
        foreach (Window w in app.Windows) TitleBar(w);
        Changed?.Invoke();
    }

    static bool WindowsDark()
    {
        try
        {
            return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch { return false; }
    }

    // ---- the theme's brushes in our colors --------------------------------------------------

    static SolidColorBrush B(Color c, byte alpha = 255)
    {
        var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    /// <summary>Every plain brush of the theme, in our palette, under the same key.</summary>
    static ResourceDictionary Recolored(ResourceDictionary app)
    {
        var ours = new ResourceDictionary();
        var theme = app.MergedDictionaries.FirstOrDefault(d => d.Source?.OriginalString.Contains("PresentationFramework.Fluent") == true);
        if (theme == null) return ours;
        var p = Now;
        var accents = new HashSet<Color>();
        foreach (var k in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush", "AccentTextFillColorPrimaryBrush",
                                  "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush", "SystemFillColorAttentionBrush", "AccentFillColorSelectedTextBackgroundBrush" })
            if (theme[k] is SolidColorBrush a) accents.Add(a.Color);

        foreach (var key in theme.Keys)
        {
            if (key is not string name || name.StartsWith("SystemColor")) continue;
            switch (theme[name])
            {
                case SolidColorBrush b:
                    ours[name] = accents.Contains(b.Color) ? B(p.Text) : Recolor(name, b.Color, p);
                    break;
                // The raised edges: one plain line instead.
                case GradientBrush when name.Contains("Border"):
                    ours[name] = name.Contains("Accent") ? Brushes.Transparent : B(name.Contains("Focused") ? p.Text : p.Edge);
                    break;
            }
        }

        void Put(SolidColorBrush b, params string[] keys) { foreach (var k in keys) ours[k] = b; }
        Put(B(p.Ground), "WindowBackground", "ApplicationBackgroundBrush", "SolidBackgroundFillColorBaseBrush", "NavigationWindowBackground", "ContentDialogBackground", "MessageBoxBackground");
        Put(B(p.Card), "CardBackgroundFillColorDefaultBrush", "CardBackground", "ExpanderHeaderBackground");
        Put(B(p.Line), "CardStrokeColorDefaultBrush", "CardBorderBrush", "ExpanderHeaderBorderBrush", "ExpanderHeaderBorderPointerOverBrush", "DividerStrokeColorDefaultBrush",
            "SeparatorBorderBrush", "ControlStrokeColorDefaultBrush", "ControlStrokeColorSecondaryBrush", "ContextMenuBorderBrush", "FlyoutBorderBrush", "ComboBoxDropDownBorderBrush",
            "ToolTipBorderBrush", "ProgressBarBackground", "SliderTrackFill");
        Put(B(p.Raised), "ContextMenuBackground", "FlyoutBackground", "ComboBoxDropDownBackground", "DatePickerPopupBackground", "ToolTipBackground", "ToolTipBackgroundBrush", "CalendarViewBackground");
        // A button is an outline; the main one is filled with the text color.
        Put(B(p.Text, 0), "ButtonBackground", "ToggleButtonBackground", "RepeatButtonBackground");
        Put(B(p.Text, 0x1C), "ButtonBackgroundPointerOver", "ToggleButtonBackgroundPointerOver", "RepeatButtonBackgroundPointerOver");
        Put(B(p.Text, 0x0E), "ButtonBackgroundPressed", "ToggleButtonBackgroundPressed", "RepeatButtonBackgroundPressed");
        Put(B(p.Edge, 0x60), "ButtonBorderBrushDisabled", "ToggleButtonBorderBrushDisabled");
        Put(B(p.Edge), "ButtonBorderBrushPressed", "ToggleButtonBorderBrushPressed");
        Put(B(p.Text), "AccentButtonBackground");
        Put(B(p.Text, 0xDD), "AccentButtonBackgroundPointerOver", "ToggleButtonBackgroundCheckedPointerOver");
        Put(B(p.Text, 0xC0), "AccentButtonBackgroundPressed", "ToggleButtonBackgroundCheckedPressed");
        Put(B(p.OnText), "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "TextOnAccentFillColorPrimaryBrush",
            "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPressed", "CheckBoxCheckGlyphForeground", "CheckBoxCheckGlyphForegroundPressed", "RadioButtonCheckGlyphFill");
        Put(B(p.Ground), "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "ComboBoxBackground", "ComboBoxBackgroundPointerOver",
            "ControlFillColorInputActiveBrush", "DatePickerBackground", "DatePickerBackgroundFocused");
        if (!IsDark) Put(B(p.Raised), "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ControlFillColorInputActiveBrush", "DatePickerBackground", "DatePickerBackgroundFocused");
        Put(B(p.Pick), "TextControlSelectionHighlightColor", "AccentFillColorSelectedTextBackgroundBrush", "ListBoxItemSelectedBackgroundThemeBrush",
            "ListBoxItemSelectedBackgroundPointerOverThemeBrush", "ListBoxItemSelectedBackgroundPressedThemeBrush", "ListBoxItemBackgroundSelectedPressedThemeBrush", "DataGridRowSelectedBackgroundThemeBrush");
        Put(B(p.Text), "ListBoxItemSelectedForegroundThemeBrush", "DataGridRowSelectedForegroundThemeBrush", "TextOnAccentFillColorSelectedTextBrush");
        Put(B(p.Text, 0x16), "SubtleFillColorSecondaryBrush");
        Put(B(p.Text, 0x24), "SubtleFillColorTertiaryBrush");
        Put(B(p.Bad), "SystemFillColorCriticalBrush");
        Put(B(p.Warn), "SystemFillColorCautionBrush");
        Put(B(p.Good), "SystemFillColorSuccessBrush");

        ours["ControlCornerRadius"] = new CornerRadius(2);
        ours["OverlayCornerRadius"] = ours["PopupCornerRadius"] = new CornerRadius(4);
        return ours;
    }

    /// <summary>One of the theme's colors in ours: its white, black and gray layers become the text color and our grounds.</summary>
    internal static Brush Recolor(string name, Color c, Palette p)
    {
        if (c.A == 0) return B(c, 0);
        var gray = Math.Abs(c.R - c.G) < 4 && Math.Abs(c.G - c.B) < 4;
        if (!gray) return B(c, c.A);   // red, green and amber keep their meaning
        var text = name.Contains("Foreground") || name.Contains("TextFill") || name.Contains("Glyph");
        if (name.StartsWith("TextFillColorDark") || name.StartsWith("TextFillColorLight")) return B(c, c.A);   // for pictures: fixed on purpose
        if (IsDark)
        {
            if (c.R > 0xE0)
                return c.A switch { 0xFF => B(p.Text), 0xC5 => B(p.Dim), 0x87 when text => B(p.Faint), 0x8B => B(p.Edge), _ => B(p.Text, c.A) };
            if (c.R < 8) return text ? B(p.OnText, c.A) : name.Contains("Smoke") ? B(c, c.A) : B(p.Line, 0xFF);
            return B(c.R switch { < 0x1A => p.Ground, < 0x20 => p.Top, < 0x24 => p.Ground, < 0x40 => p.Raised, _ => p.Line });
        }
        if (c.R < 8)
            return c.A switch
            {
                >= 0xE0 => B(p.Text), 0x9E => B(p.Dim), 0x72 => B(text ? p.Faint : p.Edge),
                _ => name.Contains("Smoke") ? B(c, c.A) : !text && c.A < 0x30 && (name.Contains("Stroke") || name.Contains("Border")) ? B(p.Line) : B(p.Text, c.A),
            };
        if (text) return B(p.OnText, c.A);
        return c.A == 0xFF ? B(c.R switch { >= 0xF9 => p.Raised, >= 0xEC => p.Ground, _ => p.Line }) : B(c, c.A);
    }

    // ---- our own names ----------------------------------------------------------------------

    /// <summary>What the theme has no name for: warnings, the spool's plastic, the lettering.</summary>
    static ResourceDictionary OwnKeys(ResourceDictionary d)
    {
        var p = Now;
        d["LookTopBrush"] = B(p.Top);
        d["LookPanelBrush"] = IsDark ? B(p.Text, 0x16) : B(p.Card);   // a panel inside a window
        // Behind a model's picture: dark enough for white filament, light enough for black.
        d["LookNightBrush"] = B(IsDark ? Color.FromRgb(0x11, 0x14, 0x16) : Color.FromRgb(0xCF, 0xD5, 0xD3));
        d["PictureBackBrush"] = B(IsDark ? Color.FromRgb(0x42, 0x47, 0x49) : Color.FromRgb(0xC9, 0xCF, 0xCE));
        d["LookWarnBrush"] = B(p.Warn);
        d["LookBadBrush"] = B(p.Bad);
        d["LookGoodBrush"] = B(p.Good);
        d["LookWarnSoftBrush"] = B(p.Warn, 0x30);
        d["SpoolFlangeBrush"] = B(p.Flange);
        d["SpoolEdgeBrush"] = B(p.FlangeEdge);
        d["SpoolHubBrush"] = B(p.Hub);
        d["SpoolHoleBrush"] = B(p.Hole);

        // Windows' own lettering for signs and gauges; Segoe UI where it is missing.
        var letters = new FontFamily("Bahnschrift, Segoe UI Variable, Segoe UI");
        d["Letters"] = letters;
        // This lettering is narrow: one size up reads like the old one.
        d["ControlContentThemeFontSize"] = d["ContentControlFontSize"] = 15.0;
        var window = new Style(typeof(Window), Application.Current.TryFindResource("DefaultWindowStyle") as Style);
        window.Setters.Add(new Setter(Window.FontFamilyProperty, letters));
        window.Setters.Add(new Setter(Window.FontSizeProperty, 15.0));
        window.Setters.Add(new Setter(Window.BackgroundProperty, new DynamicResourceExtension("SolidBackgroundFillColorBaseBrush")));
        window.Setters.Add(new Setter(Window.ForegroundProperty, new DynamicResourceExtension("TextFillColorPrimaryBrush")));
        d[typeof(Window)] = window;
        // A picker's choice starts at the left, also when it is a drawing with words.
        if (Application.Current.TryFindResource("DefaultComboBoxStyle") is Style box)
        {
            var picker = new Style(typeof(ComboBox), box);
            picker.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
            d[typeof(ComboBox)] = picker;
        }
        return d;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>The title bar in the top bar's color (Windows 11; older ones keep theirs).</summary>
    static void TitleBar(Window w)
    {
        try
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;
            var (caption, text) = _ours == null ? (-1, -1) : (Ref(Now.Top), Ref(Now.Text));   // -1: Windows' own
            DwmSetWindowAttribute(h, 35, ref caption, 4);
            DwmSetWindowAttribute(h, 36, ref text, 4);
        }
        catch { /* a nicety */ }
    }
}
