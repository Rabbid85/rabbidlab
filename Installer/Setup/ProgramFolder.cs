#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace RabbidLab.Setup;

/// <summary>the folder the console is installed in, and what Setup keeps there</summary>
public static class ProgramFolder
{
    public static string Server(string folder) => Path.Combine(folder, "RabbidLab.Server.exe");

    /// <summary>the copy of Setup that stays behind to remove it all later</summary>
    public static string Setup(string folder) => Path.Combine(folder, "Setup", "RabbidLab-Setup.exe");

    public static string InstallLog(string folder) => Path.Combine(folder, "Setup", "install.log");

    /// <summary>the risk notice that was accepted, an update with the same text doesn't ask again</summary>
    public static string Notice(string folder) => Path.Combine(folder, "RISK-NOTICE.txt");

    public static string License(string folder) => Path.Combine(folder, "LICENSE.txt");

    public static string ConsoleJson(string folder) => Path.Combine(folder, "console.json");

    /// <summary>the icon file when there is one, Defender never blocks that</summary>
    public static string Icon(string folder)
    {
        var icon = Path.Combine(folder, "RabbidLab.ico");
        return File.Exists(icon) ? icon : Server(folder);
    }

    /// <summary>why a new installation can't go in this folder, or null when it can</summary>
    public static string Problem(string folder)
    {
        try
        {
            if (!Directory.Exists(folder) || File.Exists(Server(folder)))
            {
                return null;
            }

            // an installation that didn't finish leaves its Setup folder
            var hasOtherFiles = Directory.EnumerateFileSystemEntries(folder)
                .Any(entry => !string.Equals(Path.GetFileName(entry), "Setup", StringComparison.OrdinalIgnoreCase));
            return hasOtherFiles ? $"The folder {folder} already contains other files. Select an empty folder or a new folder." : null;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
        {
            return $"Setup cannot use the folder {folder}: {e.Message}";
        }
    }

    /// <summary>what couldn't be deleted, in a sentence; null when it's all gone</summary>
    public static string Remove(string folder, ZipArchive payload, Action<string> log)
    {
        try
        {
            if (File.Exists(Server(folder)))
            {
                BusyFile.Retry(() => Directory.Delete(folder, recursive: true));
                return null;
            }

            // no program in it, so it may be somebody else's folder by now
            RemoveOwnFiles(folder, payload);
            if (!Directory.Exists(folder))
            {
                return null;
            }

            var others = $"The folder {folder} contains files that are not part of Rabbid Lab, so Setup did not delete it.";
            log(others);
            return others;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            var left = $"Some files in {folder} could not be deleted ({e.Message.Trim().TrimEnd('.')}). Delete the folder manually.";
            log(left + " " + e);
            return left;
        }
    }

    private static void RemoveOwnFiles(string folder, ZipArchive payload)
    {
        foreach (var leftover in new[] { FileSwap.StagedIn(folder), FileSwap.ReplacedIn(folder) }.Where(Directory.Exists))
        {
            BusyFile.Retry(() => Directory.Delete(leftover, recursive: true));
        }

        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var files = new List<string> { ConsoleJson(folder), InstallLog(folder), Setup(folder), License(folder), Notice(folder) };
        if (payload != null)
        {
            files.AddRange(payload.Entries.Where(entry => entry.Name.Length > 0).Select(entry => Path.Combine(folder, entry.FullName)));
        }

        var ownFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.Select(Path.GetFullPath).Where(file => file.StartsWith(root, StringComparison.OrdinalIgnoreCase)))
        {
            if (File.Exists(file))
            {
                BusyFile.Retry(() => File.Delete(file));
            }

            var parent = Path.GetDirectoryName(file);
            while (parent != null && parent.Length >= root.Length)
            {
                ownFolders.Add(parent);
                parent = Path.GetDirectoryName(parent);
            }
        }

        // the deepest first, so the ones around them are empty by then
        foreach (var path in ownFolders.OrderByDescending(path => path.Length).Concat(new[] { folder }))
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
    }
}
