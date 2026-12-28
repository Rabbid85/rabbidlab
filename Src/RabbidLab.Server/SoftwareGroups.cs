using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>A software group: packages from the Software page that install together, in order, such as the software a team needs.</summary>
public sealed class SoftwareGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }

    /// <summary>Package ids, in the order they install.</summary>
    public List<string> Apps { get; set; } = [];

    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class SoftwareGroupsFile
{
    public List<SoftwareGroup> Groups { get; set; } = [];
}

public sealed record SoftwareGroupForm(string? Id, string? Name, string? About, List<string>? Apps);

/// <summary>Software groups (software-groups.json). Installing one is the same job as installing its packages from Software, one step for each, in its order.</summary>
public sealed class SoftwareGroups(DataFolder folder, DeviceApps apps, TimeProvider clock)
{
    public const int MaxGroups = 100;
    public const int MaxName = 80;
    public const int MaxAbout = 200;

    /// <summary>A group installs as one job, so it holds no more packages than a job installs at once.</summary>
    public const int MaxApps = DeviceApps.MostAtOnce;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<SoftwareGroupsFile> file = folder.Json<SoftwareGroupsFile>("software-groups.json", Json);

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

    /// <summary>Adds a group, or changes the one with this id.</summary>
    public (SoftwareGroup? Group, string? Problem) Save(SoftwareGroupForm form, string by, string? make = null)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > MaxName || name.Any(char.IsControl))
        {
            return (null, name.Length == 0 ? "Name is required." : $"Names can be up to {MaxName} characters.");
        }
        List<string> ids = [.. (form.Apps ?? []).Distinct()];
        if (ids.Count == 0)
        {
            return (null, "Add at least one package.");
        }
        if (ids.Count > MaxApps)
        {
            return (null, $"A software group can have up to {MaxApps} packages.");
        }
        if (ids.Any(id => apps.Find(id) is null))
        {
            return (null, "One of the packages no longer exists. Reload the page and try again.");
        }
        var about = string.Concat((form.About ?? "").Where(c => !char.IsControl(c))).Trim();
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Groups.FirstOrDefault(g => g.Id != form.Id && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) is not null)
            {
                return (null, $"A software group named {name} already exists.");
            }
            var group = f.Groups.FirstOrDefault(g => g.Id == form.Id);
            if (group is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That software group no longer exists.");
                }
                if (f.Groups.Count >= MaxGroups)
                {
                    return (null, $"You can have up to {MaxGroups} software groups.");
                }
                group = new SoftwareGroup { Id = make ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant() };
                f.Groups.Add(group);
            }
            (group.Name, group.About, group.Apps) = (name, about.Length == 0 ? null : about.Length > MaxAbout ? about[..MaxAbout] : about, ids);
            (group.By, group.Changed) = (by, clock.GetUtcNow().UtcDateTime);
            file.Save(f);
            return (group, null);
        }
    }

    public SoftwareGroup? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Groups.FirstOrDefault(g => g.Id == id) is not { } group)
            {
                return null;
            }
            f.Groups.Remove(group);
            file.Save(f);
            return group;
        }
    }

    /// <summary>Takes a deleted package out of every group it was in. Gives back the groups it left.</summary>
    public IReadOnlyList<SoftwareGroup> Forget(string appId)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            List<SoftwareGroup> left = [];
            foreach (var g in f.Groups)
            {
                if (g.Apps.Remove(appId))
                {
                    left.Add(g);
                }
            }
            if (left.Count > 0)
            {
                file.Save(f);
            }
            return left;
        }
    }
}
