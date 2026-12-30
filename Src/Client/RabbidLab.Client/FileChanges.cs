using System;
using System.IO;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>New folder, Rename and Delete of the Files tool</summary>
internal static class FileChanges
{
    public static AccountAnswer Do(AccountOrder order)
    {
        if (Files.LocalPath(order.Name) is not { } path)
        {
            return AccountAnswer.Failed(order.Id, "Select a file or folder.");
        }

        return order.Space switch
        {
            "mkdir" => CreateFolder(order, path),
            "rename" => Rename(order, path),
            "delete" => DeleteAny(order, path),
            _ => AccountAnswer.Failed(order.Id, "Choose New folder, Rename or Delete."),
        };
    }

    private static AccountAnswer CreateFolder(AccountOrder order, string parent)
    {
        if (!Files.IsName(order.Query))
        {
            return AccountAnswer.Failed(order.Id, "Enter a folder name without \\ / : * ? \" < > |.");
        }

        var name = order.Query!.Trim();
        var folder = Path.Combine(parent, name);
        if (Exists(folder))
        {
            return AccountAnswer.Failed(order.Id, $"{name} is already in {parent}.");
        }

        Directory.CreateDirectory(folder);
        return Done(folder);
    }

    private static AccountAnswer Rename(AccountOrder order, string path)
    {
        if (!Files.IsName(order.Query))
        {
            return AccountAnswer.Failed(order.Id, "Enter a name without \\ / : * ? \" < > |.");
        }

        if (Files.IsKept(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} is a folder Windows or Rabbid Lab needs. It is not renamed.");
        }

        var name = order.Query!.Trim();
        var renamed = Path.Combine(Path.GetDirectoryName(path.TrimEnd('\\'))!, name);
        var isOnlyCase = string.Equals(renamed, path, StringComparison.OrdinalIgnoreCase);
        if (!isOnlyCase && Exists(renamed))
        {
            return AccountAnswer.Failed(order.Id, $"{name} is already in that folder.");
        }

        if (Directory.Exists(path))
        {
            MoveFolder(path, renamed, isOnlyCase);
        }
        else
        {
            File.Move(path, renamed);
        }

        return Done(renamed);
    }

    // .NET refuses to move a folder onto its own name in other letters
    private static void MoveFolder(string path, string renamed, bool isOnlyCase)
    {
        if (isOnlyCase)
        {
            var between = renamed + ".rabbidlab-rename";
            Directory.Move(path, between);
            path = between;
        }

        Directory.Move(path, renamed);
    }

    private static AccountAnswer DeleteAny(AccountOrder order, string path)
    {
        if (Files.IsKept(path))
        {
            return AccountAnswer.Failed(order.Id, $"{path} is a folder Windows or Rabbid Lab needs. It is not deleted.");
        }

        if (Directory.Exists(path))
        {
            DeleteFolder(new DirectoryInfo(path));
        }
        else if (File.Exists(path))
        {
            Delete(path);
        }
        else
        {
            return AccountAnswer.Failed(order.Id, $"{path} is no longer on {Machine.Name}.");
        }

        return Done(path);
    }

    /// <summary>read-only files too</summary>
    public static void Delete(string file)
    {
        File.SetAttributes(file, FileAttributes.Normal);
        File.Delete(file);
    }

    private static void DeleteFolder(DirectoryInfo folder)
    {
        if (!IsLink(folder))
        {
            RemoveWhatStopsIt(folder);
        }

        folder.Delete(recursive: true);
    }

    // one read-only file or one link in it would stop the whole folder from being deleted
    private static void RemoveWhatStopsIt(DirectoryInfo folder)
    {
        foreach (var item in folder.EnumerateFileSystemInfos())
        {
            if (item is DirectoryInfo inside)
            {
                if (IsLink(inside))
                {
                    inside.Delete();
                }
                else
                {
                    RemoveWhatStopsIt(inside);
                }
            }
            else if (item.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                item.Attributes &= ~FileAttributes.ReadOnly;
            }
        }
    }

    // it leads to somebody else's files, only the link itself is ever deleted
    private static bool IsLink(DirectoryInfo folder) => folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    private static AccountAnswer Done(string path) => new() { Ok = true, Detail = path };
}
