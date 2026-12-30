using System;
using System.Globalization;
using System.Linq;
using System.Management;

namespace RabbidLab.Client;

/// <summary>turns WMI values into text for the WMI tool</summary>
internal static class WmiText
{
    private const int LongestCell = 4000;
    private const int LongestBytes = 32;
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    public static string Of(PropertyData property) => Cut(property.Value switch
    {
        byte[] bytes when bytes.Length > LongestBytes => $"({bytes.Length} bytes)",
        byte[] bytes => BitConverter.ToString(bytes),
        ushort[] numbers when Letters(numbers) is { } word => word,
        Array list => string.Join(", ", list.Cast<object?>().Select(item => One(property.Type, item))),
        _ => One(property.Type, property.Value),
    });

    /// <summary>how the page sorts and shows the column</summary>
    public static string KindOf(PropertyData property, string text)
    {
        if (property.IsArray)
        {
            return "text";
        }

        switch (property.Type)
        {
            case CimType.SInt8:
            case CimType.UInt8:
            case CimType.SInt16:
            case CimType.UInt16:
            case CimType.SInt32:
            case CimType.UInt32:
            case CimType.SInt64:
            case CimType.UInt64:
            case CimType.Real32:
            case CimType.Real64:
                return "number";
            case CimType.DateTime:
                // text that is still what WMI gave wasn't a date
                return property.Value is string date && !IsInterval(date) && text != date ? "date" : "text";
            case CimType.Boolean:
                return "yes";
            default:
                return "text";
        }
    }

    private static string One(CimType type, object? value)
    {
        switch (value)
        {
            case ManagementBaseObject inside:
                using (inside)
                {
                    return $"({inside.ClassPath?.ClassName ?? "object"})";
                }

            case string date when type == CimType.DateTime:
                return DateOf(date);
            default:
                return Convert.ToString(value, Plain) ?? "";
        }
    }

    // 20261114183000.000000-300 is 2026-11-14 18:30:00
    private static string DateOf(string text)
    {
        try
        {
            return IsInterval(text)
                ? ManagementDateTimeConverter.ToTimeSpan(text).ToString(@"d\.hh\:mm\:ss", Plain)
                : ManagementDateTimeConverter.ToDateTime(text).ToString("yyyy-MM-dd HH:mm:ss", Plain);
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            return text;
        }
    }

    private static bool IsInterval(string date) => date.Length >= 25 && date[21] == ':';

    // a monitor's name and serial number come as a list of letter codes, with zeros after it
    private static string? Letters(ushort[] codes)
    {
        const int fewest = 8;
        if (codes.Length < fewest)
        {
            return null;
        }

        var text = new string(codes.Select(code => (char) code).ToArray()).TrimEnd('\0');
        return text.Length > 0 && text.All(letter => letter is >= ' ' and <= '~') ? text : null;
    }

    private static string Cut(string text) => text.Length > LongestCell ? text.Substring(0, LongestCell) + "…" : text;
}
