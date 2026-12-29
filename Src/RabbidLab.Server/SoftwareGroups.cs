namespace RabbidLab.Server;

/// <summary>packages that install together, in order</summary>
public sealed class SoftwareGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }

    /// <summary>package ids, first one installs first</summary>
    public List<string> Apps { get; set; } = [];

    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class SoftwareGroupsFile
{
    public List<SoftwareGroup> Groups { get; set; } = [];
}

public sealed record SoftwareGroupForm(string? Id, string? Name, string? About, List<string>? Apps);

/// <summary>the software groups, saved in software-groups.json</summary>
public sealed class SoftwareGroups(DataFolder folder, DeviceApps apps, TimeProvider clock)
{
    public const int MaxGroups = 100;
    public const int MaxName = 80;
    public const int MaxAbout = 200;

    // a group installs as one job
    public const int MaxApps = DeviceApps.MostAtOnce;

    private readonly JsonFile<SoftwareGroupsFile> file = folder.Json<SoftwareGroupsFile>("software-groups.json", JsonStyle.Indented);

    public IReadOnlyList<SoftwareGroup> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Groups];
        }
    }

    public SoftwareGroup? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Groups.FirstOrDefault(g => g.Id == id);
        }
    }

    /// <summary>add a group or change the one with this id</summary>
    public (SoftwareGroup? Group, string? Problem) Save(SoftwareGroupForm form, string by, string? newId = null)
    {
        var name = form.Name?.Trim() ?? "";
        List<string> packages = [.. (form.Apps ?? []).Distinct()];
        if (BadForm(name, packages) is { } problem)
        {
            return (null, problem);
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Groups.Any(g => g.Id != form.Id && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A software group named {name} already exists.");
            }

            var group = saved.Groups.FirstOrDefault(g => g.Id == form.Id);
            if (group is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That software group no longer exists.");
                }
                if (saved.Groups.Count >= MaxGroups)
                {
                    return (null, $"You can have up to {MaxGroups} software groups.");
                }

                group = new SoftwareGroup { Id = newId ?? Ids.New() };
                saved.Groups.Add(group);
            }

            group.Name = name;
            group.About = PlainText.Line(form.About, MaxAbout);
            group.Apps = packages;
            group.By = by;
            group.Changed = clock.GetUtcNow().UtcDateTime;
            file.Save(saved);
            return (group, null);
        }
    }

    private string? BadForm(string name, List<string> packages)
    {
        if (name.Length == 0)
        {
            return "Name is required.";
        }
        if (name.Length > MaxName || name.Any(char.IsControl))
        {
            return $"Names can be up to {MaxName} characters.";
        }
        if (packages.Count == 0)
        {
            return "Add at least one package.";
        }
        if (packages.Count > MaxApps)
        {
            return $"A software group can have up to {MaxApps} packages.";
        }
        return packages.Any(id => apps.Find(id) is null) ? "One of the packages no longer exists. Reload the page and try again." : null;
    }

    public SoftwareGroup? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Groups.FirstOrDefault(g => g.Id == id) is not { } group)
            {
                return null;
            }

            saved.Groups.Remove(group);
            file.Save(saved);
            return group;
        }
    }

    /// <summary>take a deleted package out of every group, gives back the groups that had it</summary>
    public IReadOnlyList<SoftwareGroup> Forget(string packageId)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var had = saved.Groups.Where(g => g.Apps.Remove(packageId)).ToList();
            if (had.Count > 0)
            {
                file.Save(saved);
            }
            return had;
        }
    }
}
