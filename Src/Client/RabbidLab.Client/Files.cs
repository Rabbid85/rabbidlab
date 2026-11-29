using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>
/// The Files tool in Devices, as SYSTEM: the drives, a folder's contents, a file read a piece at a time, a file written a
/// piece at a time, and New folder, Rename and Delete. Only paths on this computer's own drives. The roots of drives,
/// Windows' own folders and this client's folders are never renamed or deleted.
/// </summary>
internal static class Files
{
    /// <summary>The most of a file sent or taken in one answer: 1 MB, under the server's 2 MB limit once it is base64.</summary>
    public const int Piece = 1024 * 1024;

    private const int Most = 5000;
    private const long Largest = 4L * 1024 * 1024 * 1024;
    private const string Part = ".rabbidlab-upload";
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    public static bool Is(AccountOrder order) => order.Action is AccountOrder.Files or AccountOrder.FileRead or AccountOrder.FileWrite or AccountOrder.FileDo;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.Files => List(order),
                AccountOrder.FileRead => Read(order),
                AccountOrder.FileWrite => Write(order),
                _ => Change(order),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {e.Message.Trim().TrimEnd('.')}.");
        }
    }

    // A full path on one of this computer's drives (C:\...), never a share or a device path.
    internal static string? Local(string? path)
    {
        var p = (path ?? "").Trim().Replace('/', '\\');
        if (p.Length < 2 || p.Length > 1000 || !char.IsLetter(p[0]) || p[1] != ':' || p.StartsWith(@"\\", StringComparison.Ordinal) || p.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return null;
        }
        var full = Path.GetFullPath(p.Length == 2 ? p + "\\" : p);
        return full.Length >= 3 && full[1] == ':' ? full : null;
    }

    // A name for something in a folder: no folder in it, and nothing Windows refuses.
    internal static bool Named(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name!.Length <= 255 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim() is not ("." or "..") && name == name.TrimEnd(' ', '.');

    // What must never be renamed or deleted: a drive's root, Windows' own folders, everyone's profiles folder, and this
    // client's folders and everything in them.
    internal static bool Kept(string full)
    {
        var p = full.TrimEnd('\\');
        if (p.Length <= 2)
        {
            return true;
        }
        string[] exact =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.System), Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users"),
        };
        if (exact.Any(e => e.Length > 2 && string.Equals(e.TrimEnd('\\'), p, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        string[] inside = { AppDomain.CurrentDomain.BaseDirectory, Folder.Data };
        return inside.Any(i => i.Length > 3 && (string.Equals(i.TrimEnd('\\'), p, StringComparison.OrdinalIgnoreCase) || p.StartsWith(i.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));
    }

    // --- The drives, and a folder's contents ---------------------------------------------------------------------------
    private static AccountAnswer List(AccountOrder order)
    {
        var rows = new List<List<string>>();
        if (string.IsNullOrWhiteSpace(order.Name))
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady))
            {
                rows.Add(new List<string> { d.Name.TrimEnd('\\'), "drive", N(d.TotalSize), N(d.AvailableFreeSpace), Safe(() => d.VolumeLabel), d.DriveType == DriveType.Removable ? "usb" : "fixed" });
            }
            return new AccountAnswer { Ok = true, Columns = new List<string> { "name", "kind", "size", "free", "label", "type" }, Rows = rows };
        }
        if (Local(order.Name) is not { } path)
        {
            return AccountAnswer.Failed(order.Id, "Enter a full path on one of the computer's drives, such as C:\\Users.");
        }
        var folder = new DirectoryInfo(path);
        if (!folder.Exists)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no folder {path}.");
        }
        var more = false;
        foreach (var item in folder.EnumerateFileSystemInfos())
        {
            if (rows.Count >= Most)
            {
                more = true;
                break;
            }
            try
            {
                var dir = (item.Attributes & FileAttributes.Directory) != 0;
                rows.Add(new List<string>
                {
                    item.Name, dir ? "dir" : "file", dir ? "" : N(((FileInfo) item).Length), item.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", Plain),
                    (item.Attributes & FileAttributes.Hidden) != 0 ? "1" : "0", (item.Attributes & FileAttributes.System) != 0 ? "1" : "0",
                });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Gone or locked away since the folder was read.
            }
        }
        return new AccountAnswer { Ok = true, Detail = folder.FullName, More = more, Columns = new List<string> { "name", "kind", "size", "modified", "hidden", "system" }, Rows = rows };
    }

    // --- A file, a piece at a time -------------------------------------------------------------------------------------
    private static AccountAnswer Read(AccountOrder order)
    {
        if (Local(order.Name) is not { } path || !long.TryParse(order.Query, NumberStyles.None, Plain, out var at))
        {
            return AccountAnswer.Failed(order.Id, "Select a file to download.");
        }
        // Read while others have it open, as Explorer copies a file that is in use.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (at > file.Length)
        {
            return AccountAnswer.Failed(order.Id, $"{Path.GetFileName(path)} changed on {Machine.Name} while it was downloading.");
        }
        file.Seek(at, SeekOrigin.Begin);
        var buffer = new byte[(int) Math.Min(Piece, file.Length - at)];
        var got = 0;
        while (got < buffer.Length)
        {
            var n = file.Read(buffer, got, buffer.Length - got);
            if (n == 0)
            {
                break;
            }
            got += n;
        }
        return new AccountAnswer { Ok = true, Total = file.Length, Detail = Convert.ToBase64String(buffer, 0, got) };
    }

    // A piece goes into a part file beside the file; the last piece makes it the file. The part never stands in for it.
    private static AccountAnswer Write(AccountOrder order)
    {
        if (Local(order.Name) is not { } path || !Named(Path.GetFileName(path)) || !long.TryParse(order.Query, NumberStyles.None, Plain, out var at) || at > Largest)
        {
            return AccountAnswer.Failed(order.Id, "Choose a folder and a file name to upload to.");
        }
        if (Kept(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} is kept as it is.");
        }
        var bytes = Convert.FromBase64String(order.Description ?? "");
        if (bytes.Length > Piece)
        {
            return AccountAnswer.Failed(order.Id, "That piece of the file is too large.");
        }
        var part = path + Part;
        if (at == 0 && File.Exists(path) && order.FullName != "replace")
        {
            return AccountAnswer.Failed(order.Id, $"{Path.GetFileName(path)} is already in that folder on {Machine.Name}.");
        }
        using (var file = new FileStream(part, at == 0 ? FileMode.Create : FileMode.Open, FileAccess.Write, FileShare.None))
        {
            if (file.Length != at)
            {
                return AccountAnswer.Failed(order.Id, $"The upload of {Path.GetFileName(path)} was interrupted. Upload it again.");
            }
            file.Seek(at, SeekOrigin.Begin);
            file.Write(bytes, 0, bytes.Length);
        }
        if (order.Space != "last")
        {
            return new AccountAnswer { Ok = true, Total = at + bytes.Length };
        }
        if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        File.Move(part, path);
        return new AccountAnswer { Ok = true, Total = new FileInfo(path).Length, Detail = path };
    }

    // --- New folder, Rename and Delete ---------------------------------------------------------------------------------
    private static AccountAnswer Change(AccountOrder order)
    {
        if (Local(order.Name) is not { } path)
        {
            return AccountAnswer.Failed(order.Id, "Select a file or folder.");
        }
        switch (order.Space)
        {
            case "mkdir":
                if (!Named(order.Query))
                {
                    return AccountAnswer.Failed(order.Id, "Enter a folder name without \\ / : * ? \" < > |.");
                }
                var made = Path.Combine(path, order.Query!.Trim());
                if (Directory.Exists(made) || File.Exists(made))
                {
                    return AccountAnswer.Failed(order.Id, $"{order.Query!.Trim()} is already in {path}.");
                }
                Directory.CreateDirectory(made);
                return new AccountAnswer { Ok = true, Detail = made };
            case "rename":
                if (!Named(order.Query))
                {
                    return AccountAnswer.Failed(order.Id, "Enter a name without \\ / : * ? \" < > |.");
                }
                if (Kept(path))
                {
                    return AccountAnswer.Failed(order.Id, $"{path} is a folder Windows or Rabbid Lab needs. It is not renamed.");
                }
                var to = Path.Combine(Path.GetDirectoryName(path) ?? "", order.Query!.Trim());
                if (!string.Equals(to, path, StringComparison.OrdinalIgnoreCase) && (Directory.Exists(to) || File.Exists(to)))
                {
                    return AccountAnswer.Failed(order.Id, $"{order.Query!.Trim()} is already in that folder.");
                }
                if (Directory.Exists(path))
                {
                    Directory.Move(path, to);
                }
                else
                {
                    File.Move(path, to);
                }
                return new AccountAnswer { Ok = true, Detail = to };
            case "delete":
                if (Kept(path))
                {
                    return AccountAnswer.Failed(order.Id, $"{path} is a folder Windows or Rabbid Lab needs. It is not deleted.");
                }
                if (Directory.Exists(path))
                {
                    Unlock(new DirectoryInfo(path));
                    Directory.Delete(path, recursive: true);
                }
                else if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
                else
                {
                    return AccountAnswer.Failed(order.Id, $"{path} is no longer on {Machine.Name}.");
                }
                return new AccountAnswer { Ok = true, Detail = path };
            default:
                return AccountAnswer.Failed(order.Id, "Choose New folder, Rename or Delete.");
        }
    }

    // Read-only files would stop a folder from being deleted.
    private static void Unlock(DirectoryInfo folder)
    {
        foreach (var f in folder.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            if ((f.Attributes & FileAttributes.ReadOnly) != 0)
            {
                f.Attributes &= ~FileAttributes.ReadOnly;
            }
        }
    }

    private static string N(long n) => n.ToString(Plain);

    private static string Safe(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
