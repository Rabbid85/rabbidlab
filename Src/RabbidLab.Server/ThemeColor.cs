using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>a color out of a style sheet, 0 to 255 and the alpha 0 to 1</summary>
internal readonly partial record struct ThemeColor(double Red, double Green, double Blue, double Alpha)
{
    [GeneratedRegex(@"[\d.]+")]
    private static partial Regex Number();

    private double Highest => Math.Max(Red, Math.Max(Green, Blue));

    private double Lowest => Math.Min(Red, Math.Min(Green, Blue));

    public double Spread => Highest - Lowest;

    /// <summary>how bright it looks to people, as WCAG counts it</summary>
    public double Luminance => 0.2126 * Linear(Red) + 0.7152 * Linear(Green) + 0.0722 * Linear(Blue);

    /// <summary>#abc, #aabbcc, rgb() or rgba()</summary>
    public static ThemeColor Parse(string text)
    {
        if (text.StartsWith('#'))
        {
            var digits = text.Length == 4 ? string.Concat(text[1..].Select(digit => $"{digit}{digit}")) : text[1..];
            return new ThemeColor(Convert.ToInt32(digits[..2], 16), Convert.ToInt32(digits[2..4], 16), Convert.ToInt32(digits[4..6], 16), 1);
        }

        var numbers = Number().Matches(text).Select(number => double.Parse(number.Value, CultureInfo.InvariantCulture)).ToArray();
        return new ThemeColor(numbers[0], numbers[1], numbers[2], numbers.Length > 3 ? numbers[3] : 1);
    }

    public override string ToString()
    {
        var red = ToByte(Red);
        var green = ToByte(Green);
        var blue = ToByte(Blue);
        return Alpha < 1
            ? $"rgba({red}, {green}, {blue}, {Alpha.ToString(CultureInfo.InvariantCulture)})"
            : $"#{red:X2}{green:X2}{blue:X2}";
    }

    /// <summary>all three 0 to 1</summary>
    public (double Hue, double Saturation, double Lightness) ToHsl()
    {
        var red = Red / 255;
        var green = Green / 255;
        var blue = Blue / 255;
        var highest = Highest / 255;
        var lowest = Lowest / 255;
        var lightness = (highest + lowest) / 2;
        var spread = highest - lowest;
        if (spread == 0)
        {
            return (0, 0, lightness);
        }

        var saturation = lightness > 0.5 ? spread / (2 - highest - lowest) : spread / (highest + lowest);
        double sixths;
        if (highest == red)
        {
            sixths = (green - blue) / spread + (green < blue ? 6 : 0);
        }
        else if (highest == green)
        {
            sixths = (blue - red) / spread + 2;
        }
        else
        {
            sixths = (red - green) / spread + 4;
        }

        return (sixths / 6, saturation, lightness);
    }

    public static ThemeColor FromHsl(double hue, double saturation, double lightness, double alpha)
    {
        if (saturation == 0)
        {
            return new ThemeColor(lightness * 255, lightness * 255, lightness * 255, alpha);
        }

        var high = lightness < 0.5 ? lightness * (1 + saturation) : lightness + saturation - lightness * saturation;
        var low = 2 * lightness - high;
        return new ThemeColor(
            Channel(low, high, hue + 1.0 / 3) * 255,
            Channel(low, high, hue) * 255,
            Channel(low, high, hue - 1.0 / 3) * 255,
            alpha);
    }

    private static double Channel(double low, double high, double hue)
    {
        if (hue < 0)
        {
            hue += 1;
        }
        if (hue > 1)
        {
            hue -= 1;
        }

        return hue switch
        {
            < 1.0 / 6 => low + (high - low) * 6 * hue,
            < 0.5 => high,
            < 2.0 / 3 => low + (high - low) * (2.0 / 3 - hue) * 6,
            _ => low,
        };
    }

    private static double Linear(double channel)
    {
        var part = channel / 255;
        return part <= 0.03928 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }

    private static int ToByte(double channel) => (int) Math.Round(Math.Clamp(channel, 0, 255));
}
