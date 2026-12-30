#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RabbidLab.Setup;

/// <summary>puts new files in a folder: all of them, or none when one fails</summary>
public sealed class FileSwap
{
    private readonly string folder;
    private readonly string staged;
    private readonly string replaced;
    private readonly Action<string> log;
    private readonly List<string> files = new List<string>();
    private readonly List<string> madeFolders = new List<string>();

    // whose earlier version this swap moved away
    private readonly HashSet<string> saved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public FileSwap(string folder, Action<string> log)
    {
        this.folder = Path.GetFullPath(folder);
        this.log = log;

        staged = StagedIn(this.folder);
        replaced = ReplacedIn(this.folder);
        Clear(staged);
    }

    /// <summary>on the same drive as the program, a move there can't run out of space</summary>
    public static string StagedIn(string folder) => Path.Combine(folder, "Setup", "new");

    public static string ReplacedIn(string folder) => Path.Combine(folder, "Setup", "old");

    /// <summary>write gets the path to write the file to; nothing in the folder changes yet</summary>
    public void Add(string path, Action<string> write)
    {
        var target = Path.GetFullPath(Path.Combine(folder, path));
        if (!target.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var file = target.Substring(folder.Length + 1);
        var stagedFile = Path.Combine(staged, file);
        Directory.CreateDirectory(Path.GetDirectoryName(stagedFile));
        BusyFile.Retry(() => write(stagedFile));
        files.Add(file);
    }

    /// <summary>swaps every added file in; puts the old ones back and throws when one won't go</summary>
    public void Commit()
    {
        Clear(replaced);
        var tried = new Stack<string>();
        try
        {
            foreach (var file in files)
            {
                tried.Push(file);
                Swap(file);
            }
        }
        catch (Exception)
        {
            Undo(tried);
            throw;
        }

        Clear(staged);
        Clear(replaced);
    }

    /// <summary>drops the added files, for when one couldn't be written</summary>
    public void Cancel() => Clear(staged);

    private void Swap(string file)
    {
        var target = Path.Combine(folder, file);
        try
        {
            if (File.Exists(target))
            {
                var old = Path.Combine(replaced, file);
                Directory.CreateDirectory(Path.GetDirectoryName(old));
                BusyFile.Retry(() =>
                {
                    // one may still be there from an earlier update
                    File.Delete(old);
                    File.Move(target, old);
                });
                saved.Add(file);
            }
            else
            {
                MakeFolder(Path.GetDirectoryName(target));
            }

            BusyFile.Retry(() => File.Move(Path.Combine(staged, file), target));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // Windows leaves the name out of this one
            throw new IOException($"Setup could not replace {target}. {e.Message}");
        }
    }

    private void MakeFolder(string path)
    {
        if (Directory.Exists(path))
        {
            return;
        }

        MakeFolder(Path.GetDirectoryName(path));
        Directory.CreateDirectory(path);
        madeFolders.Add(path);
    }

    private void Undo(Stack<string> tried)
    {
        var allBack = true;
        foreach (var file in tried)
        {
            try
            {
                PutBack(file);
            }
            catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException)
            {
                allBack = false;
                log($"Could not put back {file}. The earlier file is in {replaced}. {problem.Message}");
            }
        }

        foreach (var made in Enumerable.Reverse(madeFolders).Where(IsEmpty))
        {
            Directory.Delete(made);
        }

        Clear(staged);
        if (allBack)
        {
            Clear(replaced);
            log("The files were not replaced. The earlier files are in place.");
        }
    }

    private void PutBack(string file)
    {
        var target = Path.Combine(folder, file);
        if (saved.Contains(file))
        {
            BusyFile.Retry(() =>
            {
                File.Delete(target);
                File.Move(Path.Combine(replaced, file), target);
            });
            return;
        }

        // gone from the staging folder means the one in place is ours
        if (!File.Exists(Path.Combine(staged, file)))
        {
            BusyFile.Retry(() => File.Delete(target));
        }
    }

    private static bool IsEmpty(string path) => Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any();

    private void Clear(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                BusyFile.Retry(() => Directory.Delete(path, recursive: true));
            }
        }
        catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException)
        {
            log($"Could not delete the folder {path}. {problem.Message}");
        }
    }
}
