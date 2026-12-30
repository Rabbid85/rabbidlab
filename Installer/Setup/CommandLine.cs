#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RabbidLab.Setup;

/// <summary>/name=value, -name:value or /name</summary>
public static class CommandLine
{
    /// <summary>the name in lowercase, and an empty value when there is none</summary>
    public static (string Name, string Value) Split(string arg)
    {
        var text = arg.TrimStart('/', '-');
        var at = text.IndexOfAny(new[] { '=', ':' });
        if (at < 0)
        {
            return (text.ToLowerInvariant(), "");
        }

        return (text.Substring(0, at).ToLowerInvariant(), text.Substring(at + 1).Trim('"'));
    }

    public static bool Has(IEnumerable<string> args, string name) => args.Any(arg => Split(arg).Name == name);

    /// <summary>null when the switch isn't there</summary>
    public static string ValueOf(IEnumerable<string> args, string name) =>
        args.Select(Split).FirstOrDefault(arg => arg.Name == name).Value;

    /// <summary>in quotes when it has to be, so the next program gets exactly this</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
        {
            return arg;
        }

        // windows takes a backslash literally, unless a quote comes after it
        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var letter in arg)
        {
            if (letter == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', letter == '"' ? backslashes * 2 + 1 : backslashes).Append(letter);
            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
