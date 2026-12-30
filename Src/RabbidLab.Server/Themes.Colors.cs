using System.Text.RegularExpressions;

namespace RabbidLab.Server;

// what each theme does to a color
public static partial class Themes
{
    /// <summary>how much of the hue goes into dark layers and into light text, and how dark layers get lighter</summary>
    private sealed record Tint(double Hue, double Dark, double Text, double Times, double Lift);

    private static readonly Dictionary<string, Tint> Tints = new()
    {
        ["carbon"] = new Tint(0, 0, 0, 1.28, 0.028),
        ["mocha"] = new Tint(26, 0.16, 0.12, 1.3, 0.032),
        ["slate"] = new Tint(214, 0.16, 0.07, 1.3, 0.03),
    };

    // how light a grey is in Dark and in Light: the page light grey, panels white, lines mid grey, text dark
    private static readonly (double Dark, double Light)[] Greys =
    [
        (0, 0.94),
        (0.065, 0.945),
        (0.085, 1),
        (0.11, 1),
        (0.13, 0.955),
        (0.17, 0.89),
        (0.22, 0.83),
        (0.3, 0.76),
        (0.55, 0.47),
        (0.8, 0.26),
        (1, 0.1),
    ];

    // rgb with spaces and no slash is left out on purpose, report.css has its white paper in those
    [GeneratedRegex("""
        url\([^)]*\)
        |\#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})\b
        |rgba?\(\s*\d+\s*,\s*\d+\s*,\s*\d+\s*(?:,\s*[\d.]+\s*)?\)
        |rgba?\(\s*\d+\s+\d+\s+\d+\s*/\s*[\d.]+\s*\)
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex ColorOrUrl();

    [GeneratedRegex("^#(fff|ffffff|f2f3fa)$", RegexOptions.IgnoreCase)]
    private static partial Regex White();

    /// <summary>turns every color in a value. With text it's the color of words, Light makes those dark enough to read</summary>
    public static string Turn(string value, string theme, bool onAccent = false, bool text = false) => ColorOrUrl().Replace(value, match =>
    {
        var isKept = match.Value.StartsWith("url(", StringComparison.Ordinal) || (onAccent && White().IsMatch(match.Value));
        if (isKept)
        {
            return match.Value;
        }

        var turned = ForTheme(ThemeColor.Parse(match.Value), theme);
        return (text && theme == "light" ? Readable(turned) : turned).ToString();
    });

    private static ThemeColor ForTheme(ThemeColor color, string theme)
    {
        if (theme == "light")
        {
            return ForLight(color);
        }

        var (_, saturation, lightness) = color.ToHsl();
        if (!IsGrey(color, saturation) || !Tints.TryGetValue(theme, out var tint))
        {
            return color;
        }

        return lightness < 0.3
            ? ThemeColor.FromHsl(tint.Hue / 360, tint.Dark, lightness * tint.Times + tint.Lift, color.Alpha)
            : ThemeColor.FromHsl(tint.Hue / 360, tint.Text, lightness, color.Alpha);
    }

    private static ThemeColor ForLight(ThemeColor color)
    {
        var alpha = color.Alpha;
        var (hue, saturation, lightness) = color.ToHsl();

        // a white wash gets dark, a dark one white
        if (alpha < 1 && color is { Red: > 225, Green: > 225, Blue: > 225 })
        {
            return new ThemeColor(14, 16, 32, Math.Round(alpha * 0.9, 3));
        }
        if (alpha < 1 && lightness < 0.08)
        {
            return alpha >= 0.3
                ? new ThemeColor(255, 255, 255, Math.Round(Math.Min(0.85, alpha + 0.15), 3))
                : new ThemeColor(20, 24, 44, Math.Round(alpha * 0.28, 3));
        }

        if (IsGrey(color, saturation))
        {
            return ThemeColor.FromHsl(hue, saturation * 0.55, GreyInLight(lightness), alpha);
        }

        // pastel text
        return lightness > 0.62 ? ThemeColor.FromHsl(hue, Math.Min(1, saturation * 1.05), lightness * 0.68, alpha) : color;
    }

    private static bool IsGrey(ThemeColor color, double saturation) => saturation < 0.3 || color.Spread < 36;

    private static double GreyInLight(double lightness)
    {
        for (var i = 1; i < Greys.Length; i++)
        {
            var (dark, light) = Greys[i];
            if (lightness <= dark)
            {
                var (darkBefore, lightBefore) = Greys[i - 1];
                return lightBefore + (light - lightBefore) * (lightness - darkBefore) / (dark - darkBefore);
            }
        }

        return Greys[^1].Light;
    }

    // green, amber and pastel words on white, darker until they stand out 4.5 to 1
    private static ThemeColor Readable(ThemeColor color)
    {
        var (hue, saturation, lightness) = color.ToHsl();
        if (saturation < 0.3)
        {
            return color;
        }

        while (lightness > 0.1 && ThemeColor.FromHsl(hue, saturation, lightness, 1).Luminance > 0.18)
        {
            lightness -= 0.02;
        }

        return ThemeColor.FromHsl(hue, saturation, lightness, color.Alpha);
    }
}
