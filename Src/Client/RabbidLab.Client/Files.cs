using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the Files tool, on this computer's own drives only</summary>
internal static class Files
{
    private const int MostRows = 5000;
    private const int LongestPath = 1000;
    private const int LongestName = 255;
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    // the folder itself can't be renamed or deleted, what's in it can
    private static readonly string[] KeptFolders =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Users"),
    };

    // and nothing in these
    private static readonly string[] OwnFolders = { AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), Folder.Data.TrimEnd('\\') };

    public static bool Is(AccountOrder order) => order.Action
        is AccountOrder.Files
        or AccountOrder.FileRead
        or AccountOrder.FileWrite
        or AccountOrder.FileDo;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.Files => List(order),
                AccountOrder.FileRead => FilePieces.Read(order),
                AccountOrder.FileWrite => FilePieces.Write(order),
                _ => FileChanges.Do(order),
            };
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is ArgumentException or NotSupportedException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {Errors.MessageOf(e)}.");
        }
    }

    /// <summary>the full path when it's on a drive with a letter, null for shares, devices and anything else</summary>
    internal static string? LocalPath(string? text)
    {
        var path = (text ?? "").Trim().Replace('/', '\\');
        if (path.Length is < 2 or > LongestPath || !char.IsLetter(path[0]) || path[1] != ':')
        {
            return null;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return null;
        }

        // C: alone would be whatever folder we are in on C
        var full = Path.GetFullPath(path.Length == 2 ? path + "\\" : path);

        // C:\con and the like turn into a device
        return full[1] == ':' ? full : null;
    }

    /// <summary>if it can be the name of a file or folder</summary>
    internal static bool IsName(string? text) =>
        text is { Length: > 0 and <= LongestName }
        && text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && text == text.TrimEnd(' ', '.');

    /// <summary>if Windows or we need it where it is. It's never renamed or deleted</summary>
    internal static bool IsKept(string fullPath)
    {
        var path = fullPath.TrimEnd('\\');
        var isDrive = path.Length <= 2;
        return isDrive
            || KeptFolders.Any(folder => IsSame(folder, path))
            || OwnFolders.Any(folder => IsSame(folder, path) || path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static AccountAnswer List(AccountOrder order)
    {
        if (string.IsNullOrWhiteSpace(order.Name))
        {
            return ListDrives();
        }

        if (LocalPath(order.Name) is not { } path)
        {
            return AccountAnswer.Failed(order.Id, "Enter a full path on one of the computer's drives, such as C:\\Users.");
        }

        var folder = new DirectoryInfo(path);
        if (!folder.Exists)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no folder {path}.");
        }

        var answer = new AccountAnswer
        {
            Ok = true,
            Detail = folder.FullName,
            Columns = new List<string> { "name", "kind", "size", "modified", "hidden", "system" },
            Rows = new List<List<string>>(),
        };
        foreach (var item in folder.EnumerateFileSystemInfos())
        {
            if (answer.Rows.Count >= MostRows)
            {
                answer.More = true;
                break;
            }

            try
            {
                answer.Rows.Add(RowOf(item));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // gone since the folder was read
            }
        }

        return answer;
    }

    private static AccountAnswer ListDrives()
    {
        var rows = new List<List<string>>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady)
            {
                continue;
            }

            var facts = new DriveFacts(drive);
            rows.Add(new List<string>
            {
                drive.Name.TrimEnd('\\'),
                "drive",
                facts.Size,
                facts.Free,
                facts.Label,
                drive.DriveType == DriveType.Removable ? "usb" : "fixed",
            });
        }

        return new AccountAnswer
        {
            Ok = true,
            Columns = new List<string> { "name", "kind", "size", "free", "label", "type" },
            Rows = rows,
        };
    }

    private static List<string> RowOf(FileSystemInfo item)
    {
        var size = item is FileInfo file ? file.Length.ToString(Plain) : "";
        return new List<string>
        {
            item.Name,
            item is DirectoryInfo ? "dir" : "file",
            size,
            item.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", Plain),
            item.Attributes.HasFlag(FileAttributes.Hidden) ? "1" : "0",
            item.Attributes.HasFlag(FileAttributes.System) ? "1" : "0",
        };
    }
}
