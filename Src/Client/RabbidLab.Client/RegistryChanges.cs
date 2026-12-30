using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>changes registry keys and values. Every answer has what was there before, so the console can undo it</summary>
internal static class RegistryChanges
{
    private const int LongestName = 255;
    private const string BadKeyName = "Enter a key name without a backslash or a quote.";

    /// <summary>Name has the key, Query the value, Space its type, Description its data. FullName is new for a new value</summary>
    public static AccountAnswer Set(AccountOrder order)
    {
        if (Hives.KeyPath(order.Name) is not { } path || Hives.Hidden(path)
            || order.Query is not { Length: <= LongestName } name
            || order.Space is null || !RegistryValues.Kinds.TryGetValue(order.Space, out var kind))
        {
            return AccountAnswer.Failed(order.Id, "Select a key, a value name and its type.");
        }

        using var key = Hives.Open(path, isWritable: true);
        if (key is null)
        {
            return NoKey(order, path);
        }

        var before = Before(key, name);
        if (order.FullName == "new" && before.Count > 0)
        {
            return AccountAnswer.Failed(order.Id, $"{Shown(name)} is already in this key.");
        }

        if (!ServerApi.FitsInAnswer(before))
        {
            return TooLarge(order, name);
        }

        key.SetValue(name, RegistryValues.Parse(kind, order.Description ?? ""), kind);
        return new AccountAnswer
        {
            Ok = true,
            Rows = before,
            Detail = RegistryValues.TextOf(RegistryValues.Read(key, name), kind, RegistryValues.LongestShown),
        };
    }

    /// <summary>Space says what to do with Query in the key in Name. FullName has a new name</summary>
    public static AccountAnswer Do(AccountOrder order)
    {
        if (Hives.KeyPath(order.Name) is not { } path || Hives.Hidden(path))
        {
            return AccountAnswer.Failed(order.Id, "Select a key.");
        }

        using var key = Hives.Open(path, isWritable: true);
        if (key is null)
        {
            return NoKey(order, path);
        }

        return order.Space switch
        {
            "newkey" => NewKey(order, key, path),
            "renamekey" or "deletekey" => ChangeKey(order, key, path),
            "renamevalue" or "deletevalue" => ChangeValue(order, key),
            _ => AccountAnswer.Failed(order.Id, "Choose New key, Rename or Delete."),
        };
    }

    private static AccountAnswer NewKey(AccountOrder order, RegistryKey parent, string path)
    {
        var name = (order.Query ?? "").Trim();
        if (!IsKeyName(name))
        {
            return AccountAnswer.Failed(order.Id, BadKeyName);
        }

        if (Has(parent.GetSubKeyNames(), name))
        {
            return AccountAnswer.Failed(order.Id, $"{name} is already in this key.");
        }

        parent.CreateSubKey(name)?.Dispose();
        return new AccountAnswer { Ok = true, Detail = $"{path}\\{name}" };
    }

    private static AccountAnswer ChangeKey(AccountOrder order, RegistryKey parent, string parentPath)
    {
        var name = order.Query ?? "";
        var path = $"{parentPath}\\{name}";
        if (name.Length == 0 || name.IndexOf('\\') >= 0 || !Has(parent.GetSubKeyNames(), name))
        {
            return NoKey(order, path);
        }

        if (Hives.Kept(path) || Hives.Hidden(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} is kept as it is.");
        }

        if (order.Space == "deletekey")
        {
            return DeleteKey(order, parent, name, path);
        }

        var newName = NewName(order);
        if (!IsKeyName(newName))
        {
            return AccountAnswer.Failed(order.Id, BadKeyName);
        }

        var error = RegRenameKey(parent.Handle, name, newName);
        return error == 0
            ? new AccountAnswer { Ok = true, Detail = $"{parentPath}\\{newName}" }
            : AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} did not rename the key: {Errors.OfWindows(error)}.");
    }

    private static AccountAnswer DeleteKey(AccountOrder order, RegistryKey parent, string name, string path)
    {
        var copy = RegistryExport.TextOf(path, out var problem);
        if (copy is null)
        {
            return AccountAnswer.Failed(order.Id, problem ?? $"Could not keep a copy of {path}, so it was not deleted.");
        }

        parent.DeleteSubKeyTree(name);
        return new AccountAnswer { Ok = true, Detail = copy };
    }

    private static AccountAnswer ChangeValue(AccountOrder order, RegistryKey key)
    {
        var name = order.Query ?? "";
        var before = Before(key, name);
        if (before.Count == 0)
        {
            return AccountAnswer.Failed(order.Id, $"{Shown(name)} is no longer in this key.");
        }

        if (!ServerApi.FitsInAnswer(before))
        {
            return TooLarge(order, name);
        }

        if (order.Space == "renamevalue" && RenameValue(key, name, NewName(order)) is { } problem)
        {
            return AccountAnswer.Failed(order.Id, problem);
        }

        if (order.Space == "deletevalue")
        {
            key.DeleteValue(name);
        }

        return new AccountAnswer { Ok = true, Rows = before };
    }

    // null when it worked
    private static string? RenameValue(RegistryKey key, string name, string newName)
    {
        if (newName.Length is 0 or > LongestName || name.Length == 0)
        {
            return "Enter a value name.";
        }

        if (Has(key.GetValueNames(), newName) && !newName.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            return $"{newName} is already in this key.";
        }

        if (newName.Equals(name, StringComparison.Ordinal))
        {
            return null;
        }

        var value = RegistryValues.Read(key, name)!;
        var kind = key.GetValueKind(name);

        // Windows doesn't tell Name and name apart, the old one has to go before the new one
        if (newName.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            key.DeleteValue(name);
            key.SetValue(newName, value, kind);
        }
        else
        {
            key.SetValue(newName, value, kind);
            key.DeleteValue(name);
        }

        return null;
    }

    // its type and data, empty when it isn't there
    private static List<List<string>> Before(RegistryKey key, string name)
    {
        var before = new List<List<string>>();
        if (Has(key.GetValueNames(), name))
        {
            var kind = key.GetValueKind(name);
            before.Add(new List<string> { RegistryValues.KindName(kind), RegistryValues.TextOf(RegistryValues.Read(key, name), kind) });
        }

        return before;
    }

    private static string NewName(AccountOrder order) => order.FullName?.Trim() ?? "";

    private static bool Has(string[] names, string name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static bool IsKeyName(string name) =>
        name.Length is > 0 and <= LongestName && name.IndexOfAny(new[] { '\\', '"' }) < 0 && !name.Any(char.IsControl);

    private static string Shown(string name) => name.Length == 0 ? "(Default)" : name;

    private static AccountAnswer NoKey(AccountOrder order, string path) =>
        AccountAnswer.Failed(order.Id, $"{Machine.Name} has no key {path}.");

    private static AccountAnswer TooLarge(AccountOrder order, string name) =>
        AccountAnswer.Failed(order.Id, $"{Shown(name)} is too large to keep a copy of here. Change it with a script instead.");

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegRenameKey(SafeRegistryHandle key, string subKeyName, string newKeyName);
}
