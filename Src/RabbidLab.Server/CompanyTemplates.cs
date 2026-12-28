using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>A company template: the jobs, workflows, scripts, software and the rest that one kind of company gets. It keeps what was picked by key; what those need is worked out when it is shown or exported.</summary>
public sealed class CompanyTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }

    /// <summary>What was picked, as kind:id (TemplateThing.Key).</summary>
    public List<string> Picks { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class CompanyTemplatesFile
{
    public List<CompanyTemplate> Templates { get; set; } = [];
}

public sealed record CompanyTemplateForm(string? Id, string? Name, string? About, List<string>? Picks);

/// <summary>Something a template can hold. Uses: the keys of what it does not work without. Asks: what the next company fills in for it (TemplateFiles.Asks).</summary>
public sealed record TemplateThing(string Key, string Kind, string Name, IReadOnlyList<string> Lines, IReadOnlyList<string> Uses, IReadOnlyList<string> Asks, string? By, DateTime? Changed);

/// <summary>Where an answer goes: the thing it is for, the step of a job, the value of that step, and what it was called here.</summary>
public sealed record TemplatePlace(string Of, int? Step = null, string? Value = null, string? Name = null);

public sealed record TemplateQuestion(string Key, string Label, List<TemplatePlace> For);

/// <summary>A package's file: path (the installer), files (one copied beside it) or detect (its detection script). Entry is where it is in the zip; null when installers were left out.</summary>
public sealed record TemplateInstaller(string Package, string For, string Name, string? Entry);

/// <summary>setup.json in an exported file. It names no person, no computer and nothing of the domain: those are Asks.</summary>
public sealed class TemplateContents
{
    public int Format { get; set; } = 1;
    public string Version { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public DateTime Made { get; set; }
    public List<Job> Jobs { get; set; } = [];
    public List<PersonJob> PersonJobs { get; set; } = [];
    public List<Workflow> Workflows { get; set; } = [];
    public List<PersonFlow> PersonWorkflows { get; set; } = [];
    public List<DeviceScript> Scripts { get; set; } = [];
    public List<DeviceApp> Packages { get; set; } = [];
    public List<SoftwareGroup> SoftwareGroups { get; set; } = [];
    public List<SetupBlock> Blocks { get; set; } = [];
    public List<Setup> Setups { get; set; } = [];
    public List<DevicePolicy> Policies { get; set; } = [];
    public List<DeviceGroup> Groups { get; set; } = [];

    /// <summary>The policy each group in the file uses, by the group's id.</summary>
    public Dictionary<string, string> GroupPolicies { get; set; } = [];
    public List<Role> Roles { get; set; } = [];
    public List<AlertType> AlertTypes { get; set; } = [];
    public List<TemplateQuestion> Asks { get; set; } = [];
    public List<TemplateInstaller> Installers { get; set; } = [];
}

/// <summary>The company templates, kept in templates.json.</summary>
public sealed class CompanyTemplates(DataFolder folder, TimeProvider clock)
{
    public const int Most = 50;
    public const int MaxName = 80;
    public const int MaxAbout = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<CompanyTemplatesFile> file = folder.Json<CompanyTemplatesFile>("templates.json", Json);

    public IReadOnlyList<CompanyTemplate> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Templates.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public CompanyTemplate? Find(string? id) => All().FirstOrDefault(t => t.Id == id);

    /// <summary>Adds a template, or changes the one with this id. known: the keys there are now; a pick that is not one of them is left out.</summary>
    public (CompanyTemplate? Template, string? Problem) Save(CompanyTemplateForm form, IReadOnlySet<string> known, string by)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > MaxName || name.Any(char.IsControl))
        {
            return (null, name.Length == 0 ? "Name is required." : $"Names can be up to {MaxName} characters.");
        }
        var about = string.Concat((form.About ?? "").Where(c => !char.IsControl(c))).Trim();
        if (about.Length > MaxAbout)
        {
            return (null, $"The description can be up to {MaxAbout} characters.");
        }
        List<string> picks = [.. (form.Picks ?? []).Where(known.Contains).Distinct()];
        if (picks.Count == 0)
        {
            return (null, "Select at least one item for the template.");
        }
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Templates.Any(t => t.Id != form.Id && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A template named {name} already exists.");
            }
            var template = f.Templates.FirstOrDefault(t => t.Id == form.Id);
            if (template is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That template no longer exists.");
                }
                if (f.Templates.Count >= Most)
                {
                    return (null, $"You can have up to {Most} templates.");
                }
                template = new CompanyTemplate { Id = NewId() };
                f.Templates.Add(template);
            }
            (template.Name, template.About, template.Picks) = (name, about.Length == 0 ? null : about, picks);
            (template.By, template.Changed) = (by, clock.GetUtcNow().UtcDateTime);
            file.Save(f);
            return (template, null);
        }
    }

    public (CompanyTemplate? Template, string? Problem) Copy(string id, string by)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Templates.FirstOrDefault(t => t.Id == id) is not { } from)
            {
                return (null, "That template no longer exists.");
            }
            if (f.Templates.Count >= Most)
            {
                return (null, $"You can have up to {Most} templates.");
            }
            var start = from.Name.Length > MaxName - 9 ? from.Name[..(MaxName - 9)].Trim() : from.Name;
            var name = $"{start} copy";
            for (var n = 2; f.Templates.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
            {
                name = $"{start} copy {n}";
            }
            var made = new CompanyTemplate { Id = NewId(), Name = name, About = from.About, Picks = [.. from.Picks], By = by, Changed = clock.GetUtcNow().UtcDateTime };
            f.Templates.Add(made);
            file.Save(f);
            return (made, null);
        }
    }

    public CompanyTemplate? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Templates.FirstOrDefault(t => t.Id == id) is not { } gone)
            {
                return null;
            }
            f.Templates.Remove(gone);
            file.Save(f);
            return gone;
        }
    }

    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
}

/// <summary>The installers of packages, on their file shares, read by the server as its own account.</summary>
public partial class InstallerShare
{
    // C$, ADMIN$ and IPC$: a package that names one could export this server's own files.
    [GeneratedRegex(@"^\\\\[^\\]+\\([A-Za-z]|ADMIN|IPC)\$(\\|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Administrative();

    /// <summary>A file's size, or why it can't be read.</summary>
    public (long Size, string? Problem) Look(string path)
    {
        if (Administrative().IsMatch(path))
        {
            return (0, $"{path} is on an administrative share. Move the installer to a file share.");
        }
        try
        {
            return (SizeOf(path), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (0, $"The server could not read {path}. It reads it as {Environment.UserDomainName}\\{Environment.MachineName}$.");
        }
    }

    /// <summary>Why installers can't be copied to this folder, or null.</summary>
    public string? FolderProblem(string path)
    {
        var parts = path.TrimEnd('\\').Split('\\');
        return !path.StartsWith(@"\\", StringComparison.Ordinal) || parts.Length < 4 || path.Length > 180 || !parts.Skip(2).All(Folders.IsName) ? @"Enter the share for the installers as a path, such as \\FS01\Software."
            : Administrative().IsMatch(path) ? "Installers cannot go on an administrative share. Enter a file share." : null;
    }

    public virtual bool Has(string path) => File.Exists(path);

    /// <summary>Writes a file that is not there yet, under its own name only once all of it is there.</summary>
    public virtual async Task Put(string path, Func<Stream, Task> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            await using (var to = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
            {
                await write(to);
            }
            File.Move(part, path);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
    }

    // Opened, not only looked up: the folder can list a file the server may not read.
    protected virtual long SizeOf(string path)
    {
        using var file = Open(path);
        return file.Length;
    }

    public virtual Stream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
}
