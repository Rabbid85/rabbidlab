using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>Registry tool, as SYSTEM, 64-bit view: list keys and values, set a value, create, rename or delete keys and values, export and import .reg. HKLM\SAM and HKLM\SECURITY are never opened. Each change returns the old data so the console can undo it.</summary>
internal static class Hives
{
    private const int Most = 2000;
    private const int MostText = 4000;
    private const int MostExport = 1536 * 1024;
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    private static readonly string[] Roots = { "HKEY_CLASSES_ROOT", "HKEY_LOCAL_MACHINE", "HKEY_USERS", "HKEY_CURRENT_CONFIG" };
    private static readonly string[] Secret = { @"HKEY_LOCAL_MACHINE\SAM", @"HKEY_LOCAL_MACHINE\SECURITY" };
    private static readonly Dictionary<string, RegistryValueKind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["REG_SZ"] = RegistryValueKind.String, ["REG_EXPAND_SZ"] = RegistryValueKind.ExpandString, ["REG_DWORD"] = RegistryValueKind.DWord,
        ["REG_QWORD"] = RegistryValueKind.QWord, ["REG_MULTI_SZ"] = RegistryValueKind.MultiString, ["REG_BINARY"] = RegistryValueKind.Binary,
    };

    public static bool Is(AccountOrder order) => order.Action is AccountOrder.RegKeys or AccountOrder.RegSet or AccountOrder.RegDo or AccountOrder.RegExport or AccountOrder.RegImport;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.RegKeys => Keys(order),
                AccountOrder.RegSet => Set(order),
                AccountOrder.RegDo => Change(order),
                AccountOrder.RegExport => Export(order),
                _ => Import(order),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException or InvalidOperationException or FormatException or OverflowException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {e.Message.Trim().TrimEnd('.')}.");
        }
    }

    // A key's path, tidied: the hive's full name first, never SAM or SECURITY. Null when it can't be one.
    internal static string? KeyPath(string? path)
    {
        var p = (path ?? "").Trim().Trim('\\').Replace('/', '\\');
        while (p.IndexOf(@"\\", StringComparison.Ordinal) >= 0)
        {
            p = p.Replace(@"\\", @"\");
        }
        // A quote would end reg.exe's argument early (Reg), past the check that keeps SAM and SECURITY out.
        if (p.Length == 0 || p.Length > 1000 || p.IndexOf('"') >= 0 || p.Any(char.IsControl))
        {
            return null;
        }
        var root = Roots.FirstOrDefault(r => p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
        return root is null ? null : root + p.Substring(root.Length);
    }

    internal static bool Hidden(string path) => Secret.Any(s => path.Equals(s, StringComparison.OrdinalIgnoreCase) || path.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase));

    // The keys right under a hive (SOFTWARE, SYSTEM, someone's profile): never renamed or deleted here.
    internal static bool Kept(string path) => path.Count(c => c == '\\') < (path.StartsWith("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase) ? 1 : 2);

    private static RegistryKey? Open(string path, bool write)
    {
        var at = path.IndexOf('\\');
        var root = at < 0 ? path : path.Substring(0, at);
        var hive = root.ToUpperInvariant() switch
        {
            "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot, "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine, "HKEY_USERS" => RegistryHive.Users, _ => RegistryHive.CurrentConfig,
        };
        var bas = RegistryKey.OpenBaseKey(hive, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
        if (at < 0)
        {
            return bas;
        }
        using (bas)
        {
            return bas.OpenSubKey(path.Substring(at + 1), write);
        }
    }

    // --- Subkeys and values ---
    private static AccountAnswer Keys(AccountOrder order)
    {
        var rows = new List<List<string>>();
        if (string.IsNullOrWhiteSpace(order.Name))
        {
            rows.AddRange(Roots.Select(r => new List<string> { "k", r, "", "", "" }));
            return new AccountAnswer { Ok = true, Rows = rows };
        }
        if (KeyPath(order.Name) is not { } path)
        {
            return AccountAnswer.Failed(order.Id, @"Enter a key under HKEY_LOCAL_MACHINE, HKEY_USERS, HKEY_CLASSES_ROOT or HKEY_CURRENT_CONFIG, such as HKLM\SOFTWARE.");
        }
        if (Hidden(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} holds the password hashes of the accounts on {Machine.Name}. It is not opened.");
        }
        using var key = Open(path, false);
        if (key is null)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no key {path}.");
        }
        var more = false;
        var users = path.Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase);
        foreach (var name in key.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (rows.Count >= Most)
            {
                more = true;
                break;
            }
            var (subs, vals) = ("", "");
            try
            {
                using var sub = key.OpenSubKey(name, false);
                if (sub is not null)
                {
                    (subs, vals) = (sub.SubKeyCount.ToString(Plain), sub.ValueCount.ToString(Plain));
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Listed, but its insides are locked.
            }
            rows.Add(new List<string> { "k", name, subs, vals, users ? Who(name) : Hidden($"{path}\\{name}") ? "secret" : "" });
        }
        foreach (var name in key.GetValueNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (rows.Count >= 2 * Most)
            {
                more = true;
                break;
            }
            var kind = key.GetValueKind(name);
            rows.Add(new List<string> { "v", name, KindName(kind), Raw(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), kind) });
        }
        return new AccountAnswer { Ok = true, Detail = path, More = more, Rows = rows };
    }

    // Who a profile under HKEY_USERS belongs to, by its SID.
    internal static string Who(string sid)
    {
        var bare = sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) ? sid.Substring(0, sid.Length - 8) : sid;
        try
        {
            return new SecurityIdentifier(bare).Translate(typeof(NTAccount)).Value;
        }
        catch (Exception e) when (e is ArgumentException or IdentityNotMappedException or SystemException)
        {
            return "";
        }
    }

    internal static string KindName(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => "REG_SZ", RegistryValueKind.ExpandString => "REG_EXPAND_SZ", RegistryValueKind.DWord => "REG_DWORD", RegistryValueKind.QWord => "REG_QWORD",
        RegistryValueKind.MultiString => "REG_MULTI_SZ", RegistryValueKind.Binary => "REG_BINARY", RegistryValueKind.None => "REG_NONE", _ => "REG_" + kind.ToString().ToUpperInvariant(),
    };

    // A value as text: strings as they are, numbers in decimal, lines of a multi-string one per line, bytes in hex.
    internal static string Raw(object? value, RegistryValueKind kind)
    {
        var text = value switch
        {
            null => "",
            string s => s,
            string[] lines => string.Join("\n", lines),
            byte[] bytes => string.Join(" ", bytes.Take(MostText / 3).Select(b => b.ToString("x2", Plain))),
            int n when kind == RegistryValueKind.DWord => unchecked((uint) n).ToString(Plain),
            long n when kind == RegistryValueKind.QWord => unchecked((ulong) n).ToString(Plain),
            _ => Convert.ToString(value, Plain) ?? "",
        };
        return text.Length > MostText ? text.Substring(0, MostText) : text;
    }

    private static object Parse(string kind, string text) => Kinds[kind] switch
    {
        RegistryValueKind.DWord => unchecked((int) uint.Parse(text.Trim(), NumberStyles.None, Plain)),
        RegistryValueKind.QWord => unchecked((long) ulong.Parse(text.Trim(), NumberStyles.None, Plain)),
        RegistryValueKind.MultiString => text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray(),
        RegistryValueKind.Binary => text.Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(h => byte.Parse(h, NumberStyles.HexNumber, Plain)).ToArray(),
        _ => text,
    };

    // What a value was, to put back: none when it was not there.
    private static List<List<string>> Was(RegistryKey key, string name)
    {
        if (!key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return new List<List<string>>();
        }
        var kind = key.GetValueKind(name);
        return new List<List<string>> { new() { KindName(kind), Raw(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), kind) } };
    }

    // --- Set a value ---
    private static AccountAnswer Set(AccountOrder order)
    {
        if (KeyPath(order.Name) is not { } path || Hidden(path) || order.Query is not { Length: <= 255 } name || order.Space is null || !Kinds.ContainsKey(order.Space))
        {
            return AccountAnswer.Failed(order.Id, "Select a key, a value name and its type.");
        }
        using var key = Open(path, true);
        if (key is null)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no key {path}.");
        }
        var was = Was(key, name);
        if (order.FullName == "new" && was.Count > 0)
        {
            return AccountAnswer.Failed(order.Id, $"{(name.Length == 0 ? "(Default)" : name)} is already in this key.");
        }
        key.SetValue(name, Parse(order.Space, order.Description ?? ""), Kinds[order.Space]);
        return new AccountAnswer { Ok = true, Rows = was, Detail = Raw(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), Kinds[order.Space]) };
    }

    // --- Create, rename, delete ---
    private static AccountAnswer Change(AccountOrder order)
    {
        if (KeyPath(order.Name) is not { } path || Hidden(path))
        {
            return AccountAnswer.Failed(order.Id, "Select a key.");
        }
        var name = order.Query ?? "";
        var to = order.FullName?.Trim() ?? "";
        using var key = Open(path, true);
        if (key is null)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no key {path}.");
        }
        switch (order.Space)
        {
            case "newkey":
                if (name.Trim().Length is 0 or > 255 || name.IndexOf('\\') >= 0 || name.IndexOf('"') >= 0 || name.Any(char.IsControl))
                {
                    return AccountAnswer.Failed(order.Id, "Enter a key name without a backslash or a quote.");
                }
                if (key.GetSubKeyNames().Contains(name.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    return AccountAnswer.Failed(order.Id, $"{name.Trim()} is already in this key.");
                }
                key.CreateSubKey(name.Trim())?.Dispose();
                return new AccountAnswer { Ok = true, Detail = $"{path}\\{name.Trim()}" };
            case "renamekey":
            case "deletekey":
                var whole = $"{path}\\{name}";
                if (name.Length == 0 || name.IndexOf('\\') >= 0 || !key.GetSubKeyNames().Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no key {whole}.");
                }
                if (Kept(whole) || Hidden(whole))
                {
                    return AccountAnswer.Failed(order.Id, $"{whole} is kept as it is.");
                }
                if (order.Space == "renamekey")
                {
                    if (to.Length is 0 or > 255 || to.IndexOf('\\') >= 0 || to.IndexOf('"') >= 0 || to.Any(char.IsControl))
                    {
                        return AccountAnswer.Failed(order.Id, "Enter a key name without a backslash or a quote.");
                    }
                    var code = RegRenameKey(key.Handle, name, to);
                    return code == 0 ? new AccountAnswer { Ok = true, Detail = $"{path}\\{to}" }
                        : AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} did not rename the key: {new System.ComponentModel.Win32Exception(code).Message.Trim().TrimEnd('.')}.");
                }
                // Kept as .reg text first, so it can be put back.
                var kept = ExportText(whole, out var problem);
                if (kept is null)
                {
                    return AccountAnswer.Failed(order.Id, problem ?? $"Could not keep a copy of {whole}, so it was not deleted.");
                }
                key.DeleteSubKeyTree(name);
                return new AccountAnswer { Ok = true, Detail = kept };
            case "renamevalue":
            case "deletevalue":
                var old = Was(key, name);
                if (old.Count == 0)
                {
                    return AccountAnswer.Failed(order.Id, $"{(name.Length == 0 ? "(Default)" : name)} is no longer in this key.");
                }
                var kind = key.GetValueKind(name);
                var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (order.Space == "renamevalue")
                {
                    if (to.Length is 0 or > 255 || name.Length == 0)
                    {
                        return AccountAnswer.Failed(order.Id, "Enter a value name.");
                    }
                    if (key.GetValueNames().Contains(to, StringComparer.OrdinalIgnoreCase) && !to.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        return AccountAnswer.Failed(order.Id, $"{to} is already in this key.");
                    }
                    key.SetValue(to, value!, kind);
                    if (!to.Equals(name, StringComparison.Ordinal))
                    {
                        key.DeleteValue(name);
                    }
                    return new AccountAnswer { Ok = true, Rows = old };
                }
                key.DeleteValue(name);
                return new AccountAnswer { Ok = true, Rows = old };
            default:
                return AccountAnswer.Failed(order.Id, "Choose New key, Rename or Delete.");
        }
    }

    // --- .reg export and import ---
    private static AccountAnswer Export(AccountOrder order)
    {
        if (KeyPath(order.Name) is not { } path || Hidden(path) || path.IndexOf('\\') < 0)
        {
            return AccountAnswer.Failed(order.Id, "Select a key under a hive to export.");
        }
        var text = ExportText(path, out var problem);
        return text is null ? AccountAnswer.Failed(order.Id, problem ?? "Could not export the key.") : new AccountAnswer { Ok = true, Detail = text };
    }

    private static string? ExportText(string path, out string? problem)
    {
        problem = null;
        // reg.exe takes the path in quotes: a quote in it would end the path there and pass the rest on as more arguments.
        if (path.IndexOf('"') >= 0 || path.Any(char.IsControl))
        {
            problem = $"{path} has a quote in its name, so it is not exported here.";
            return null;
        }
        var file = System.IO.Path.Combine(Folder.Jobs, $"export-{Guid.NewGuid():N}.reg");
        try
        {
            Directory.CreateDirectory(Folder.Jobs);
            if (Reg($"export \"{path}\" \"{file}\" /y /reg:64") is { } failed)
            {
                problem = failed;
                return null;
            }
            if (new FileInfo(file).Length > MostExport * 2)
            {
                problem = $"{path} is too large to keep a copy of here. Export it with a script instead.";
                return null;
            }
            return File.ReadAllText(file, Encoding.Unicode);
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Left for the next sweep of the jobs folder.
            }
        }
    }

    private static AccountAnswer Import(AccountOrder order)
    {
        var text = order.Description ?? "";
        if (!text.StartsWith("Windows Registry Editor Version 5.00", StringComparison.Ordinal) || text.Length > MostExport)
        {
            return AccountAnswer.Failed(order.Id, "That is not a registry export.");
        }
        // Every key it writes must be one this tool may change.
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("[", StringComparison.Ordinal)))
        {
            var key = KeyPath(line.Trim('[', ']').TrimStart('-'));
            if (key is null || Hidden(key))
            {
                return AccountAnswer.Failed(order.Id, "That registry export has a key this tool does not change.");
            }
        }
        var file = System.IO.Path.Combine(Folder.Jobs, $"import-{Guid.NewGuid():N}.reg");
        try
        {
            Directory.CreateDirectory(Folder.Jobs);
            File.WriteAllText(file, text, Encoding.Unicode);
            return Reg($"import \"{file}\" /reg:64") is { } failed ? AccountAnswer.Failed(order.Id, failed) : new AccountAnswer { Ok = true };
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Left for the next sweep of the jobs folder.
            }
        }
    }

    // Windows' own reg.exe (the 64-bit one, from either kind of process): null when it worked, or what it said.
    private static string? Reg(string arguments)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var exe = System.IO.Path.Combine(windows, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32", "reg.exe");
        using var run = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true });
        if (run is null)
        {
            return "Windows did not start reg.exe.";
        }
        var said = run.StandardError.ReadToEnd();
        run.StandardOutput.ReadToEnd();
        if (!run.WaitForExit(30000))
        {
            run.Kill();
            return "reg.exe did not finish in 30 seconds.";
        }
        return run.ExitCode == 0 ? null : $"Windows on {Machine.Name} said: {said.Replace("ERROR:", "").Trim().TrimEnd('.')}.";
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegRenameKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, string subKeyName, string newKeyName);
}
