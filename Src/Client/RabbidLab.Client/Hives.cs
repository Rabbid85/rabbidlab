using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Security.Principal;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the Registry tool, always the 64-bit side. The keys with the password hashes are never opened</summary>
internal static class Hives
{
    private const int MostRows = 2000;
    private const int LongestPath = 1000;
    private const string ClassesSuffix = "_Classes";

    private static readonly Dictionary<string, RegistryHive> Roots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HKEY_CLASSES_ROOT"] = RegistryHive.ClassesRoot,
        ["HKEY_LOCAL_MACHINE"] = RegistryHive.LocalMachine,
        ["HKEY_USERS"] = RegistryHive.Users,
        ["HKEY_CURRENT_CONFIG"] = RegistryHive.CurrentConfig,
    };

    private static readonly string[] Secret = { @"HKEY_LOCAL_MACHINE\SAM", @"HKEY_LOCAL_MACHINE\SECURITY" };

    public static bool Is(AccountOrder order) => order.Action
        is AccountOrder.RegKeys
        or AccountOrder.RegSet
        or AccountOrder.RegDo
        or AccountOrder.RegExport
        or AccountOrder.RegImport;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.RegKeys => List(order),
                AccountOrder.RegSet => RegistryChanges.Set(order),
                AccountOrder.RegDo => RegistryChanges.Do(order),
                AccountOrder.RegExport => RegistryExport.Export(order),
                _ => RegistryExport.Import(order),
            };
        }
        catch (Exception e) when (Errors.IsNoAccess(e)
            || e is ArgumentException or InvalidOperationException or FormatException or OverflowException or Win32Exception)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {Errors.MessageOf(e)}.");
        }
    }

    /// <summary>a key's path with the full name of its hive in front, null when it can't be one</summary>
    internal static string? KeyPath(string? text)
    {
        var path = (text ?? "").Trim().Trim('\\').Replace('/', '\\');
        while (path.IndexOf(@"\\", StringComparison.Ordinal) >= 0)
        {
            path = path.Replace(@"\\", @"\");
        }

        // a quote would end the path early in reg.exe's arguments, past the check on the secret keys
        if (path.Length is 0 or > LongestPath || path.IndexOf('"') >= 0 || path.Any(char.IsControl))
        {
            return null;
        }

        var root = Roots.Keys.FirstOrDefault(name => IsIn(path, name));
        return root is null ? null : root + path.Substring(root.Length);
    }

    internal static bool Hidden(string path) => Secret.Any(key => IsIn(path, key));

    /// <summary>if it's right under a hive, such as SOFTWARE or somebody's profile. Those are never renamed or deleted</summary>
    internal static bool Kept(string path)
    {
        var depth = path.Count(letter => letter == '\\');
        return depth < (IsIn(path, "HKEY_CLASSES_ROOT") ? 1 : 2);
    }

    private static bool IsIn(string path, string key) =>
        path.Equals(key, StringComparison.OrdinalIgnoreCase) || path.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>null when there's no such key</summary>
    internal static RegistryKey? Open(string path, bool isWritable)
    {
        var parts = path.Split(new[] { '\\' }, 2);
        var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
        var root = RegistryKey.OpenBaseKey(Roots[parts[0]], view);
        if (parts.Length == 1)
        {
            return root;
        }

        using (root)
        {
            return root.OpenSubKey(parts[1], isWritable);
        }
    }

    // a row for each key: k, name, how many keys and values are in it, and who or secret. For each value: v, name, type and data
    private static AccountAnswer List(AccountOrder order)
    {
        if (string.IsNullOrWhiteSpace(order.Name))
        {
            var roots = Roots.Keys.Select(root => new List<string> { "k", root, "", "", "" }).ToList();
            return new AccountAnswer { Ok = true, Rows = roots };
        }

        if (KeyPath(order.Name) is not { } path)
        {
            return AccountAnswer.Failed(order.Id, @"Enter a key under HKEY_LOCAL_MACHINE, HKEY_USERS, HKEY_CLASSES_ROOT or HKEY_CURRENT_CONFIG, such as HKLM\SOFTWARE.");
        }

        if (Hidden(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} holds the password hashes of the accounts on {Machine.Name}. It is not opened.");
        }

        using var key = Open(path, isWritable: false);
        if (key is null)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no key {path}.");
        }

        var keys = key.GetSubKeyNames();
        var values = key.GetValueNames();
        var rows = new List<List<string>>();
        rows.AddRange(Sorted(keys).Take(MostRows).Select(name => KeyRow(key, path, name)));
        rows.AddRange(Sorted(values).Take(2 * MostRows - rows.Count).Select(name => ValueRow(key, name)));
        return new AccountAnswer
        {
            Ok = true,
            Detail = path,
            More = keys.Length > MostRows || keys.Length + values.Length > 2 * MostRows,
            Rows = rows,
        };
    }

    private static IEnumerable<string> Sorted(string[] names) => names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

    private static List<string> KeyRow(RegistryKey parent, string path, string name)
    {
        var keys = "";
        var values = "";
        try
        {
            using var key = parent.OpenSubKey(name, writable: false);
            if (key is not null)
            {
                keys = key.SubKeyCount.ToString(CultureInfo.InvariantCulture);
                values = key.ValueCount.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // it's listed, only not what's in it
        }

        string note;
        if (path.Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase))
        {
            note = Who(name);
        }
        else
        {
            note = Hidden($"{path}\\{name}") ? "secret" : "";
        }

        return new List<string> { "k", name, keys, values, note };
    }

    private static List<string> ValueRow(RegistryKey key, string name)
    {
        var kind = key.GetValueKind(name);
        return new List<string>
        {
            "v",
            name,
            RegistryValues.KindName(kind),
            RegistryValues.TextOf(RegistryValues.Read(key, name), kind, RegistryValues.LongestShown),
        };
    }

    /// <summary>if a key in HKEY_USERS is somebody's profile, not a service's</summary>
    internal static bool IsPerson(string sid) =>
        sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !sid.EndsWith(ClassesSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>whose profile a key in HKEY_USERS is, blank when nobody knows</summary>
    internal static string Who(string sid)
    {
        var isClasses = sid.EndsWith(ClassesSuffix, StringComparison.OrdinalIgnoreCase);
        var account = isClasses ? sid.Substring(0, sid.Length - ClassesSuffix.Length) : sid;
        try
        {
            return new SecurityIdentifier(account).Translate(typeof(NTAccount)).Value;
        }
        catch (SystemException)
        {
            return "";
        }
    }
}
