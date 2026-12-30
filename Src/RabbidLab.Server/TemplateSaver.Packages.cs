using System.IO.Compression;
using System.Security.Cryptography;

namespace RabbidLab.Server;

public sealed partial class TemplateSaver
{
    private const int MostFolders = 50;

    private async Task<(string? Problem, string? Note)> SavePackage(TemplateImportRun run, DeviceApp app)
    {
        var here = apps.Find(app.Id);
        var installers = run.File.Installers.FindAll(installer => installer.Package == app.Id);
        string? note = null;
        if (installers.Count > 0)
        {
            if (FolderFor(run, app, here) is not { } folder)
            {
                return ("It needs the share for its installer.", null);
            }

            if (installers.TrueForAll(installer => installer.Entry is null))
            {
                var names = PlainText.Listed([.. installers.Select(installer => installer.Name)]);
                note = $"Copy {names} to {folder}. The file has no installers in it.";
            }
            else
            {
                folder = await CopyInstallers(run.Import.File, installers, folder);
            }

            UseFolder(app, installers, folder);
        }

        var form = new AppForm(
            here?.Id,
            app.Name,
            app.Winget,
            app.Publisher,
            app.About,
            app.Category,
            app.Shows,
            app.Type,
            app.Version,
            app.Path,
            app.Framework,
            app.Switches,
            app.Command,
            app.Detect,
            app.TimeLimit,
            app.Codes,
            app.Restart,
            app.Uninstall,
            app.Steps,
            app.Files);
        return (apps.Save(form, run.By, app.Id).Problem, note);
    }

    private string? SaveSoftwareGroup(TemplateImportRun run, SoftwareGroup group)
    {
        var form = new SoftwareGroupForm(softwareGroups.Find(group.Id)?.Id, group.Name, group.About, group.Apps);
        return softwareGroups.Save(form, run.By, group.Id).Problem;
    }

    // where its installer is now, or a folder of its own on the share from the answers
    private static string? FolderFor(TemplateImportRun run, DeviceApp app, DeviceApp? here)
    {
        if (here?.Path is { Length: > 0 } path)
        {
            return path[..path.LastIndexOf('\\')];
        }

        return run.Answer("share") is [var root, ..] ? $"{root.TrimEnd('\\')}\\{Folders.Name(app.Name)}" : null;
    }

    private static void UseFolder(DeviceApp app, List<TemplateInstaller> installers, string folder)
    {
        app.Path = PathOf("path").FirstOrDefault();
        app.Files = [.. PathOf("files")];
        if (app.Detect is { Type: "script" } detect && PathOf("detect").FirstOrDefault() is { } script)
        {
            app.Detect = detect with { Value = script };
        }

        IEnumerable<string> PathOf(string part) =>
            installers.Where(installer => installer.For == part).Select(installer => $"{folder}\\{installer.Name}");
    }

    // gives back the folder they ended up in
    private async Task<string> CopyInstallers(string file, List<TemplateInstaller> installers, string wanted)
    {
        await using var zip = await ZipFile.OpenReadAsync(file);
        var entries = installers
            .Where(installer => installer.Entry is not null)
            .Select(installer => (installer.Name, Entry: zip.GetEntry(installer.Entry!)!))
            .ToList();
        var folder = await FreeFolder(wanted, entries);
        foreach (var (name, entry) in entries)
        {
            var path = $"{folder}\\{name}";
            if (!share.Has(path))
            {
                await share.Put(path, to => TemplateReader.Unpack(entry, to, entry.Length, CancellationToken.None));
            }
        }

        return folder;
    }

    // "7-Zip (2)" when 7-Zip has other files with these names. never overwrite somebody's installer
    private async Task<string> FreeFolder(string wanted, List<(string Name, ZipArchiveEntry Entry)> entries)
    {
        if (await IsFree(wanted))
        {
            return wanted;
        }

        for (var number = 2; number <= MostFolders; number++)
        {
            var folder = $"{wanted} ({number})";
            if (await IsFree(folder))
            {
                return folder;
            }
        }

        throw new IOException($"{wanted} has other files with these names.");

        async Task<bool> IsFree(string folder)
        {
            foreach (var (name, entry) in entries)
            {
                var path = $"{folder}\\{name}";
                if (share.Has(path) && !await IsSameFile(path, entry))
                {
                    return false;
                }
            }

            return true;
        }
    }

    private async Task<bool> IsSameFile(string path, ZipArchiveEntry entry)
    {
        var (size, problem) = share.Look(path);
        if (problem is not null || size != entry.Length)
        {
            return false;
        }

        await using var there = share.Open(path);
        await using var packed = await entry.OpenAsync();
        var hash = await SHA256.HashDataAsync(there);
        var packedHash = await SHA256.HashDataAsync(packed);
        return hash.SequenceEqual(packedHash);
    }
}
