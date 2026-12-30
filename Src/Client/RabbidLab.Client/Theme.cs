using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>the colours, dark or light like Windows' own apps. Colour shows a state, the main button has the lab's accent</summary>
internal sealed class Theme
{
    private const string DefaultAccent = "#5900FF";

    public bool IsLight { get; private set; }
    public Color Background { get; private set; }
    public Color Side { get; private set; }
    public Color Line { get; private set; }
    public Color Text { get; private set; }
    public Color Heading { get; private set; }
    public Color Soft { get; private set; }
    public Color Muted { get; private set; }
    public Color Button { get; private set; }
    public Color ButtonLine { get; private set; }
    public Color Hover { get; private set; }
    public Color Card { get; private set; }
    public Color Edge { get; private set; }
    public Color Ring { get; private set; }
    public Color Ok { get; private set; }
    public Color Warn { get; private set; }
    public Color Bad { get; private set; }
    public Color Off { get; private set; }
    public Color Accent { get; private set; }
    public Color AccentSoft { get; private set; }

    /// <summary>accent is the lab's own, as #RRGGBB</summary>
    public static Theme Current(string? accent)
    {
        var color = Parse(accent) ?? Parse(DefaultAccent)!.Value;
        return AppsAreLight() ? Light(color) : Dark(color);
    }

    /// <summary>ok, warn or bad, anything else is grey</summary>
    public Color ColorOf(string tone) => tone switch
    {
        "ok" => Ok,
        "warn" => Warn,
        "bad" => Bad,
        _ => Off,
    };

    /// <summary>share is how much of the second colour goes in, 0 to 1</summary>
    public static Color Mix(Color first, Color second, float share) => Color.FromArgb(
        255,
        (int) (first.R + (second.R - first.R) * share),
        (int) (first.G + (second.G - first.G) * share),
        (int) (first.B + (second.B - first.B) * share));

    private static Theme Light(Color accent) => new()
    {
        IsLight = true,
        Background = Rgb(0xFFFFFF),
        Side = Rgb(0xFAFAFA),
        Line = Rgb(0xE7E7EA),
        Text = Rgb(0x18181B),
        Heading = Rgb(0x09090B),
        Soft = Rgb(0x52525B),
        Muted = Rgb(0x71717A),
        Button = Rgb(0xFFFFFF),
        ButtonLine = Rgb(0xE4E4E7),
        Hover = Rgb(0xF4F4F5),
        Card = Rgb(0xFAFAFA),
        Edge = Rgb(0xE1E1E5),
        Ring = Rgb(0xE7E7EA),
        Ok = Rgb(0x16935A),
        Warn = Rgb(0xB7791F),
        Bad = Rgb(0xD23A50),
        Off = Rgb(0x6B7085),
        Accent = accent,
        AccentSoft = accent,
    };

    private static Theme Dark(Color accent) => new()
    {
        Background = Rgb(0x0A0A0C),
        Side = Rgb(0x0F0F12),
        Line = Rgb(0x1D1D21),
        Text = Rgb(0xECECEF),
        Heading = Rgb(0xFAFAFA),
        Soft = Rgb(0xA1A1AA),
        Muted = Rgb(0x71717A),
        Button = Rgb(0x161619),
        ButtonLine = Rgb(0x27272A),
        Hover = Rgb(0x1E1E22),
        Card = Rgb(0x121215),
        Edge = Rgb(0x26262B),
        Ring = Rgb(0x222226),
        Ok = Rgb(0x5FD4A0),
        Warn = Rgb(0xF2BE6B),
        Bad = Rgb(0xFF6B7D),
        Off = Rgb(0x8A8FA8),
        Accent = accent,
        AccentSoft = Mix(accent, Color.White, 0.35f),
    };

    private static Color Rgb(int color) => Color.FromArgb(255, Color.FromArgb(color));

    private static Color? Parse(string? hex)
    {
        if (hex is null || hex.Length != 7 || hex[0] != '#')
        {
            return null;
        }

        var isColor = int.TryParse(hex.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color);
        return isColor ? Rgb(color) : null;
    }

    // Settings, Personalization, Colors
    private static bool AppsAreLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 1;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
