using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>turns registry values into text and back</summary>
internal static class RegistryValues
{
    /// <summary>a list only shows this much of a value</summary>
    public const int LongestShown = 4000;

    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    /// <summary>the types that can be set</summary>
    public static readonly Dictionary<string, RegistryValueKind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["REG_SZ"] = RegistryValueKind.String,
        ["REG_EXPAND_SZ"] = RegistryValueKind.ExpandString,
        ["REG_DWORD"] = RegistryValueKind.DWord,
        ["REG_QWORD"] = RegistryValueKind.QWord,
        ["REG_MULTI_SZ"] = RegistryValueKind.MultiString,
        ["REG_BINARY"] = RegistryValueKind.Binary,
    };

    public static string KindName(RegistryValueKind kind)
    {
        if (kind == RegistryValueKind.None)
        {
            return "REG_NONE";
        }

        return Kinds.FirstOrDefault(known => known.Value == kind).Key ?? "REG_" + kind.ToString().ToUpperInvariant();
    }

    /// <summary>%SystemRoot% stays %SystemRoot%</summary>
    public static object? Read(RegistryKey key, string name) =>
        key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

    /// <summary>numbers in decimal, bytes in hex, and each string of a multi-string on a line of its own</summary>
    public static string TextOf(object? value, RegistryValueKind kind, int longest = int.MaxValue)
    {
        var text = value switch
        {
            null => "",
            string one => one,
            string[] lines => string.Join("\n", lines),
            byte[] bytes => string.Join(" ", bytes.Take(longest / 3).Select(one => one.ToString("x2", Plain))),
            int number when kind == RegistryValueKind.DWord => unchecked((uint) number).ToString(Plain),
            long number when kind == RegistryValueKind.QWord => unchecked((ulong) number).ToString(Plain),
            _ => Convert.ToString(value, Plain) ?? "",
        };
        return text.Length > longest ? text.Substring(0, longest) : text;
    }

    /// <summary>throws when the text isn't what the type needs</summary>
    public static object Parse(RegistryValueKind kind, string text)
    {
        switch (kind)
        {
            case RegistryValueKind.DWord:
                return unchecked((int) uint.Parse(text.Trim(), NumberStyles.None, Plain));
            case RegistryValueKind.QWord:
                return unchecked((long) ulong.Parse(text.Trim(), NumberStyles.None, Plain));
            case RegistryValueKind.MultiString:
                var lines = text.Split('\r', '\n').Select(line => line.Trim());
                return lines.Where(line => line.Length > 0).ToArray();
            case RegistryValueKind.Binary:
                var bytes = text.Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                return bytes.Select(one => byte.Parse(one, NumberStyles.HexNumber, Plain)).ToArray();
            default:
                return text;
        }
    }
}
