using System;
using System.IO;
using System.Linq;
using System.Text;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>.reg files, written and read by Windows' own reg.exe</summary>
internal static class RegistryExport
{
    private const string Header = "Windows Registry Editor Version 5.00";
    private const int Longest = 1536 * 1024;

    public static AccountAnswer Export(AccountOrder order)
    {
        if (Hives.KeyPath(order.Name) is not { } path || Hives.Hidden(path) || path.IndexOf('\\') < 0)
        {
            return AccountAnswer.Failed(order.Id, "Select a key under a hive to export.");
        }

        var text = TextOf(path, out var problem);
        return text is null
            ? AccountAnswer.Failed(order.Id, problem ?? "Could not export the key.")
            : new AccountAnswer { Ok = true, Detail = text };
    }

    /// <summary>null with a problem when it can't be exported, or wouldn't fit in an answer</summary>
    public static string? TextOf(string path, out string? problem)
    {
        problem = null;

        // reg.exe would take what comes after a quote as more arguments
        if (path.IndexOf('"') >= 0 || path.Any(char.IsControl))
        {
            problem = $"{path} has a quote in its name, so it is not exported here.";
            return null;
        }

        var file = Path.Combine(Folder.Jobs, $"export-{Guid.NewGuid():N}.reg");
        try
        {
            Directory.CreateDirectory(Folder.Jobs);
            problem = Reg($"export \"{path}\" \"{file}\" /y /reg:64");
            if (problem is not null)
            {
                return null;
            }

            // two bytes for each letter
            if (new FileInfo(file).Length <= Longest * 2)
            {
                var text = File.ReadAllText(file, Encoding.Unicode);
                if (ServerApi.FitsInAnswer(text))
                {
                    return text;
                }
            }

            problem = $"{path} is too large to keep a copy of here. Export it with a script instead.";
            return null;
        }
        finally
        {
            Delete(file);
        }
    }

    /// <summary>puts back what an export has, when every key in it is one this tool may change</summary>
    public static AccountAnswer Import(AccountOrder order)
    {
        var text = order.Description ?? "";
        if (!text.StartsWith(Header, StringComparison.Ordinal) || text.Length > Longest)
        {
            return AccountAnswer.Failed(order.Id, "That is not a registry export.");
        }

        var keys = text.Split('\r', '\n').Select(line => line.Trim()).Where(line => line.StartsWith("[", StringComparison.Ordinal));
        if (!keys.All(IsAllowed))
        {
            return AccountAnswer.Failed(order.Id, "That registry export has a key this tool does not change.");
        }

        var file = Path.Combine(Folder.Jobs, $"import-{Guid.NewGuid():N}.reg");
        try
        {
            Directory.CreateDirectory(Folder.Jobs);
            File.WriteAllText(file, text, Encoding.Unicode);
            return Reg($"import \"{file}\" /reg:64") is { } problem
                ? AccountAnswer.Failed(order.Id, problem)
                : new AccountAnswer { Ok = true };
        }
        finally
        {
            Delete(file);
        }
    }

    // a minus in front deletes the key
    private static bool IsAllowed(string line) =>
        Hives.KeyPath(line.Trim('[', ']').TrimStart('-')) is { } key && !Hives.Hidden(key);

    // null when it worked
    private static string? Reg(string arguments)
    {
        var reg = WindowsTool.Run("reg.exe", arguments, TimeSpan.FromSeconds(30));
        return reg.ExitCode switch
        {
            null => "reg.exe did not finish in 30 seconds.",
            0 => null,
            _ => $"Windows on {Machine.Name} said: {reg.Error.Replace("ERROR:", "").Trim().TrimEnd('.')}.",
        };
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
            // the service sweeps this folder when it starts
        }
    }
}
