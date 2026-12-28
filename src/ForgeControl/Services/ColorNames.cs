using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>What anyone would call a filament's color: "Orange", "Dark blue". For reading a list, not for matching spools.</summary>
public static class ColorNames
{
    public static string Of(Color? color)
    {
        if (color is not { A: > 40 } c) return "";
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), light = (max + min) / 2, span = max - min;
        var sat = span < 0.001 ? 0 : span / (1 - Math.Abs(2 * light - 1));
        if (max < 0.16) return "Black";
        if (min > 0.90) return "White";
        if (span < 0.07 || sat < 0.12) return light > 0.82 ? "White" : light > 0.6 ? "Light gray" : light > 0.3 ? "Gray" : "Dark gray";
        var hue = max == r ? 60 * (((g - b) / span + 6) % 6) : max == g ? 60 * ((b - r) / span + 2) : 60 * ((r - g) / span + 4);
        // Orange turns brown in the dark and beige when it is pale.
        if (hue is >= 12 and < 48)
        {
            if (light > 0.74) return hue < 22 ? "Peach" : "Beige";
            if (light < 0.38 || sat < 0.45) return light < 0.2 ? "Dark brown" : "Brown";
            return hue < 40 ? "Orange" : "Gold";
        }
        var name = hue switch { < 12 or >= 345 => "red", < 68 => "yellow", < 160 => "green", < 190 => "teal", < 255 => "blue", < 290 => "purple", _ => "pink" };
        if (name == "red" && light > 0.68) name = "pink";
        var said = light < 0.27 ? "dark " + name : light > 0.76 && name != "pink" ? "light " + name : name;
        return char.ToUpper(said[0]) + said[1..];
    }
}
