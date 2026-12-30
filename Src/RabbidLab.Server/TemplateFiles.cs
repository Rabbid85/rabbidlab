using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>what a template can hold, and the file it exports: a zip with setup.json and the installers when wanted</summary>
public sealed partial class TemplateFiles(
    Jobs jobs,
    Workflows workflows,
    PersonJobs people,
    DeviceScripts scripts,
    DeviceApps apps,
    SoftwareGroups softwareGroups,
    SetupStore setups,
    Images images,
    DevicePolicies policies,
    DeviceGroups groups,
    Roles roles,
    Alerts alerts,
    InstallerShare share,
    TimeProvider clock)
{
    public const string Extension = ".rabbidlab";

    /// <summary>how setup.json is written</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Json), Json)!;

    /// <summary>the keys picked, with everything those need all the way down</summary>
    public static IReadOnlySet<string> WithNeeds(IEnumerable<string> picks, IReadOnlyList<TemplateThing> things)
    {
        var byKey = things.ToDictionary(thing => thing.Key);
        HashSet<string> found = [];
        Stack<string> left = new(picks);
        while (left.TryPop(out var key))
        {
            if (byKey.TryGetValue(key, out var thing) && found.Add(key))
            {
                foreach (var need in thing.Uses)
                {
                    left.Push(need);
                }
            }
        }

        return found;
    }

    /// <summary>the files on a share a package is made of. part is path, files or detect</summary>
    public static IEnumerable<(string Part, string Path)> InstallersOf(DeviceApp app)
    {
        if (app.Type == DeviceApps.Winget)
        {
            yield break;
        }

        if (!string.IsNullOrEmpty(app.Path))
        {
            yield return ("path", app.Path);
        }

        foreach (var file in app.Files ?? [])
        {
            yield return ("files", file);
        }

        if (app.Detect is { Type: "script" } detect)
        {
            yield return ("detect", detect.Value);
        }
    }

    /// <summary>a name for the file, without what windows doesn't allow in one</summary>
    public static string FileName(string? wanted, string template)
    {
        var name = Folders.Cleaned(wanted ?? "");
        if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^Extension.Length].Trim(' ', '.');
        }

        name = AppJson.FirstOf(name, Folders.Cleaned(template), "Template");
        return name[..Math.Min(name.Length, CompanyTemplates.LongestName)] + Extension;
    }

    /// <summary>setup.json of a template</summary>
    public TemplateContents ContentsOf(CompanyTemplate template, bool withInstallers)
    {
        var contents = ContentsOf(WithNeeds(template.Picks, Things()), withInstallers);
        contents.Name = template.Name;
        contents.About = template.About;
        return contents;
    }

    /// <summary>the packages of a template that have files, how big those are and why they can't be read</summary>
    public IReadOnlyList<(DeviceApp App, long Size, string? Problem)> Installers(CompanyTemplate template)
    {
        var keys = WithNeeds(template.Picks, Things());
        List<(DeviceApp, long, string?)> found = [];
        foreach (var app in OwnApps().Where(app => keys.Contains($"app:{app.Id}")))
        {
            var files = InstallersOf(app).Select(file => share.Look(file.Path)).ToList();
            if (files.Count > 0)
            {
                found.Add((app, files.Sum(file => file.Size), files.Find(file => file.Problem is not null).Problem));
            }
        }

        return found;
    }

    /// <summary>writes the zip as it goes, installers can be bigger than the memory</summary>
    public async Task Write(TemplateContents contents, Stream to, CancellationToken stop)
    {
        await using var zip = await ZipArchive.CreateAsync(to, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, stop);
        await using (var setup = await zip.CreateEntry("setup.json").OpenAsync(stop))
        {
            await JsonSerializer.SerializeAsync(setup, contents, Json, stop);
        }

        foreach (var installer in contents.Installers.Where(installer => installer.Entry is not null))
        {
            await using var file = share.Open(PathOf(installer));
            // installers are packed already
            await using var entry = await zip.CreateEntry(installer.Entry!, CompressionLevel.NoCompression).OpenAsync(stop);
            await file.CopyToAsync(entry, stop);
        }
    }

    private string PathOf(TemplateInstaller installer)
    {
        var app = apps.Find(installer.Package) ?? throw new IOException("A package was deleted during the export.");
        var ending = $"\\{installer.Name}";
        var path = InstallersOf(app).FirstOrDefault(file => file.Part == installer.For && file.Path.EndsWith(ending, StringComparison.Ordinal)).Path
            ?? throw new IOException("A package was changed during the export.");
        return share.Look(path).Problem is { } problem ? throw new IOException(problem) : path;
    }
}
