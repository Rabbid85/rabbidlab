using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>A group of computers. Every computer is in one: where its own facts put it, or where someone put it by hand. A role has a level in each group (Role.Levels).</summary>
public sealed class DeviceGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>The group it is inside, or null. In a role it follows that group's level until the role gives it its own.</summary>
    public string? Parent { get; set; }
    public string? By { get; set; }
    public DateTime? Made { get; set; }
}

public sealed class GroupsFile
{
    public List<DeviceGroup> Groups { get; set; } = [];
}

/// <summary>The groups computers are in (groups.json), and who may do what in each. A role has a level for a group: No access, View, View and run, View, run and change, or all of it with remove.
/// A level caps what that role's own permissions do there; one role's permission never joins another role's level. A computer nobody's level reaches is not shown to them at all.</summary>
public sealed class DeviceGroups(DataFolder folder, TimeProvider clock)
{
    public const string Servers = "servers";
    public const string Controllers = "dcs";
    public const string Workstations = "workstations";
    public const string Laptops = "laptops";

    /// <summary>Where computers someone had put in tier 1 went when tiers became groups.</summary>
    public const string WasTierOne = "tier1";

    public const int None = 0;
    public const int View = 1;
    public const int Run = 2;
    public const int Change = 3;
    public const int Remove = 4;
    public const int MostGroups = 60;
    public const int MostName = 40;
    public const int MostReason = 120;

    public static readonly IReadOnlyList<string> LevelNames = ["No access", "View", "View and run", "View, run and change", "View, run, change and remove"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<GroupsFile> file = folder.Json<GroupsFile>("groups.json", Json);

    private static List<DeviceGroup> Starting() =>
    [
        new() { Id = Servers, Name = "Servers" }, new() { Id = Controllers, Name = "Domain controllers", Parent = Servers },
        new() { Id = Workstations, Name = "Workstations" }, new() { Id = Laptops, Name = "Laptops", Parent = Workstations },
    ];

    /// <summary>What puts a computer in a group by itself, or null for a group computers only reach by hand.</summary>
    public static string? Rule(string id) => id switch
    {
        Servers => "It runs Windows Server",
        Controllers => "It is a domain controller",
        Laptops => "It is a laptop or a tablet",
        Workstations => "It is any other computer",
        _ => null,
    };

    /// <summary>The group a computer gets by itself, from what its client says it is.</summary>
    public static string Auto(Client c) => c.Dc ? Controllers : c.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true ? Servers : c.Laptop ? Laptops : Workstations;

    /// <summary>The level a permission needs in a computer's group. Seeing is View, taking a computer out of Devices is Remove, what is kept about it here (its group, fields and notes) is Change, and everything done on the computer itself is Run.</summary>
    public static int Needs(string permission) => permission switch
    {
        Permissions.SeatsRemove or Permissions.SeatsDecommission => Remove,
        Permissions.SeatsGroups or Permissions.SeatsFields or Permissions.SeatsFieldsSecret => Change,
        Permissions.SeatsView or Permissions.SeatsNew or Permissions.SeatsApprove or Permissions.SeatsReject or Permissions.WindowsView => View,
        _ => Run,
    };

    /// <summary>The permissions a group's level decides. The page is told which of them work in each group for whoever is signed in.</summary>
    public static readonly IReadOnlyList<string> Working =
    [
        Permissions.SeatsView, Permissions.SeatsNew, Permissions.SeatsApprove, Permissions.SeatsReject, Permissions.WindowsView,
        Permissions.SeatsActions, Permissions.SeatsInstalls, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows, Permissions.SeatsWmi, Permissions.SeatsRemove, Permissions.SeatsDecommission,
        Permissions.SeatsFields, Permissions.SeatsFieldsSecret, Permissions.SeatsGroups, Permissions.WindowsCreate, Permissions.WindowsChange, Permissions.WindowsDelete, Permissions.Processes, Permissions.Services,
        Permissions.Shell, Permissions.Events, Permissions.Files, Permissions.Registry, Permissions.Drives, Permissions.Screen, Permissions.SeatsBlock,
    ];

    /// <summary>Every group, each one followed by the groups inside it. The four that computers go into by themselves are always there.</summary>
    public IReadOnlyList<DeviceGroup> All()
    {
        lock (file.Gate)
        {
            return Ordered(Read());
        }
    }

    public DeviceGroup? Find(string? id) => id is null ? null : All().FirstOrDefault(g => g.Id == id);

    /// <summary>The group a computer is in: where someone put it, while that group exists, or the one it gets by itself.</summary>
    public string Of(Client c) => c.Group is { } put && Find(put) is not null ? put : Auto(c);

    /// <summary>A group and the groups it is inside, nearest first.</summary>
    public IReadOnlyList<string> Chain(string id)
    {
        var all = All();
        List<string> chain = [];
        for (var g = all.FirstOrDefault(x => x.Id == id); g is not null && !chain.Contains(g.Id); g = all.FirstOrDefault(x => x.Id == g.Parent))
        {
            chain.Add(g.Id);
        }
        return chain.Count == 0 ? [id] : chain;
    }

    public IReadOnlyList<string> Chain(Client c) => Chain(Of(c));

    /// <summary>A group and every group inside it.</summary>
    public IReadOnlyList<string> With(string id) => [.. All().Where(g => g.Id == id || g.Parent == id).Select(g => g.Id)];

    /// <summary>Whether a computer is in this group or one inside it.</summary>
    public bool Holds(string id, Client c) => Chain(c).Contains(id);

    /// <summary>Makes a group, or with an id renames one. Why not, or null with the group.</summary>
    public (DeviceGroup? Group, string? Problem) Save(string? id, string? name, string? parent, string by)
    {
        var n = name?.Trim() ?? "";
        if (n.Length is 0 or > MostName || n.Any(char.IsControl))
        {
            return (null, $"Enter a group name of up to {MostName} characters.");
        }
        lock (file.Gate)
        {
            var f = Read();
            if (f.Groups.Any(g => g.Id != id && string.Equals(g.Name, n, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A group named {n} already exists.");
            }
            if (!string.IsNullOrEmpty(id))
            {
                if (f.Groups.FirstOrDefault(g => g.Id == id) is not { } old)
                {
                    return (null, "That group no longer exists.");
                }
                old.Name = n;
                file.Save(f);
                return (old, null);
            }
            if (f.Groups.Count >= MostGroups)
            {
                return (null, $"You can have up to {MostGroups} groups.");
            }
            var inside = string.IsNullOrEmpty(parent) ? null : f.Groups.FirstOrDefault(g => g.Id == parent);
            if (!string.IsNullOrEmpty(parent) && inside is null)
            {
                return (null, "The group to put it inside no longer exists.");
            }
            if (inside?.Parent is not null)
            {
                return (null, $"{inside.Name} is inside another group, so a group cannot go inside it.");
            }
            var made = new DeviceGroup { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(), Name = n, Parent = inside?.Id, By = by, Made = clock.GetUtcNow().UtcDateTime };
            f.Groups.Add(made);
            file.Save(f);
            return (made, null);
        }
    }

    /// <summary>Deletes a group that holds nothing. held: how many computers are in it now.</summary>
    public (DeviceGroup? Group, string? Problem) Delete(string id, int held)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (f.Groups.FirstOrDefault(g => g.Id == id) is not { } gone)
            {
                return (null, "That group no longer exists.");
            }
            if (Rule(id) is not null)
            {
                return (null, $"Computers go into {gone.Name} by themselves, so it cannot be deleted. It can be renamed.");
            }
            if (f.Groups.Any(g => g.Parent == id))
            {
                return (null, $"{gone.Name} has groups inside it. Delete those first.");
            }
            if (held > 0)
            {
                return (null, $"{gone.Name} holds {held} computer{(held == 1 ? "" : "s")}. Move {(held == 1 ? "it" : "them")} to another group first.");
            }
            f.Groups.Remove(gone);
            file.Save(f);
            return (gone, null);
        }
    }

    /// <summary>Tiers became groups: makes the group for computers someone had put in tier 1, once, when there are any.</summary>
    public void KeepTierOne()
    {
        lock (file.Gate)
        {
            var f = Read();
            if (f.Groups.All(g => g.Id != WasTierOne))
            {
                f.Groups.Add(new DeviceGroup { Id = WasTierOne, Name = "Tier 1", By = "Rabbid Lab", Made = clock.GetUtcNow().UtcDateTime });
                file.Save(f);
            }
        }
    }

    // The file as it is, with any of the four starting groups it lacks put back.
    private GroupsFile Read()
    {
        var f = file.Read();
        foreach (var g in Starting().Where(g => f.Groups.All(x => x.Id != g.Id)))
        {
            f.Groups.Add(g);
        }
        // A group whose parent is gone, or is itself inside another, stands by itself.
        foreach (var g in f.Groups.Where(g => g.Parent is not null && f.Groups.FirstOrDefault(x => x.Id == g.Parent) is not { Parent: null }))
        {
            g.Parent = null;
        }
        return f;
    }

    private static List<DeviceGroup> Ordered(GroupsFile f) =>
        [.. f.Groups.Where(g => g.Parent is null).SelectMany(g => f.Groups.Where(x => x.Parent == g.Id).Prepend(g)).Select(g => new DeviceGroup { Id = g.Id, Name = g.Name, Parent = g.Parent, By = g.By, Made = g.Made })];

    // --- Who may do what on a computer ---

    private static (DeviceGroups Groups, Roles Roles, Who Who) For(HttpContext context) =>
        (context.RequestServices.GetRequiredService<DeviceGroups>(), context.RequestServices.GetRequiredService<Roles>(), Who.Of(context.User));

    /// <summary>Whether one of someone's roles has this permission and a level in the computer's group that lets it work there.</summary>
    public static bool Can(HttpContext context, string permission, Client c)
    {
        var (groups, roles, who) = For(context);
        return roles.Works(who, permission, groups.Chain(c), Needs(permission));
    }

    /// <summary>Whether one of someone's roles has this permission and at least this level in the computer's group.</summary>
    public static bool CanAt(HttpContext context, string permission, Client c, int level)
    {
        var (groups, roles, who) = For(context);
        return roles.Works(who, permission, groups.Chain(c), level);
    }

    /// <summary>Whether any of someone's roles has a level in the computer's group at all. With none, the computer is not theirs to know of.</summary>
    public static bool Sees(HttpContext context, Client c)
    {
        var (groups, roles, who) = For(context);
        return roles.Best(who, groups.Chain(c)) > None;
    }

    /// <summary>The answer to send when the permission doesn't work on every one of these computers, or null when it does.</summary>
    public static IResult? Refuse(HttpContext context, string permission, IEnumerable<Client> on)
    {
        var no = on.Where(c => !Can(context, permission, c)).ToList();
        if (no.Count == 0)
        {
            return null;
        }
        // One they may not know of is answered as if it weren't there.
        return no.FirstOrDefault(c => !Sees(context, c)) is not null ? Gone() : Results.Json(new { error = Why(context, no) }, statusCode: StatusCodes.Status403Forbidden);
    }

    public static IResult Gone() => Results.NotFound(new { error = "That computer is no longer in Devices." });

    public static string Why(HttpContext context, IReadOnlyList<Client> no)
    {
        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        return no.Count == 1
            ? $"Your roles cannot do this on {no[0].Computer}. It is in {groups.Find(groups.Of(no[0]))?.Name ?? "a group"}, where your roles' level does not reach this far."
            : $"Your roles cannot do this on {string.Join(", ", no.Take(3).Select(c => c.Computer))}{(no.Count > 3 ? $" and {no.Count - 3} more" : "")}. Your roles' level in their groups does not reach this far.";
    }

    /// <summary>The ids of the computers, decommissioned ones too, that none of someone's roles has a level for: left out of every list that names computers.</summary>
    public static HashSet<string> HiddenIds(HttpContext context)
    {
        var clients = context.RequestServices.GetRequiredService<Clients>();
        return [.. clients.All().Concat(clients.Gone()).Where(c => !Sees(context, c)).Select(c => c.Id)];
    }

    /// <summary>Tiers became groups: computers, workflows and watched programs that were set to a tier move to the group it became. Run at start, and after a recovery file from before groups is restored.</summary>
    public static void FromTiers(IServiceProvider services)
    {
        if (services.GetRequiredService<Clients>().TiersToGroups())
        {
            services.GetRequiredService<DeviceGroups>().KeepTierOne();
        }
        services.GetRequiredService<Workflows>().TiersToGroups();
        services.GetRequiredService<Watching>().TiersToGroups();
    }

    /// <summary>A request about one computer by its id in the address (/api/clients/{id}/…, /api/windows/{id}/…) from someone whose roles have no level in its group: answered as if the computer weren't there, whatever the route checks itself.</summary>
    public static bool Hidden(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        var rest = path.StartsWith("/api/clients/", StringComparison.OrdinalIgnoreCase) ? path["/api/clients/".Length..]
            : path.StartsWith("/api/windows/", StringComparison.OrdinalIgnoreCase) ? path["/api/windows/".Length..] : null;
        if (rest is null || context.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }
        var id = rest.Split('/')[0];
        var clients = context.RequestServices.GetRequiredService<Clients>();
        return (clients.Find(id) ?? clients.FindGone(id)) is { } c && !Sees(context, c);
    }
}

/// <summary>/api/devices/groups and /api/clients/group: the groups, making and deleting them, and moving computers between them.</summary>
public static class GroupsApi
{
    public static void MapGroupsApi(this WebApplication app)
    {
        // The groups, for whoever sees computers or roles: how many computers each holds that they may see, their own level there, and each role's level for people who see roles.
        app.MapGet("/api/devices/groups", (HttpContext context, DeviceGroups groups, Clients clients, Roles roles) =>
        {
            if (!Access.Can(context, Permissions.SeatsView) && !Access.Can(context, Permissions.AccessView) && !Access.Can(context, Permissions.SeatsSettings))
            {
                return Access.NotAllowed();
            }
            var who = Who.Of(context.User);
            var all = groups.All();
            var held = clients.All().Where(c => DeviceGroups.Sees(context, c)).GroupBy(groups.Of).ToDictionary(g => g.Key, g => g.Count());
            var levels = Access.Can(context, Permissions.AccessView) ? roles.Levels(all, groups.Chain) : null;
            return Results.Ok(new
            {
                levels = DeviceGroups.LevelNames,
                canManage = Access.Can(context, Permissions.SeatsSettings),
                groups = all.Select(g => new
                {
                    id = g.Id, name = g.Name, parent = g.Parent, rule = DeviceGroups.Rule(g.Id), by = g.By, made = g.Made,
                    computers = held.GetValueOrDefault(g.Id),
                    // The best level of their own roles here, and which of their device permissions work here: the page greys out what doesn't, and a computer moves only between groups where Change computer groups does.
                    mine = roles.Best(who, groups.Chain(g.Id)),
                    works = DeviceGroups.Working.Where(p => roles.Works(who, p, groups.Chain(g.Id), DeviceGroups.Needs(p))),
                    roles = levels?.Select(r => new { id = r.Role.Id, name = r.Role.Name, color = r.Role.Color, level = r.Levels[g.Id].Level, own = r.Levels[g.Id].Own }),
                }),
            });
        });

        // Makes a group, or renames one. A group of its own starts with nobody but Administrator in it; one inside another starts with that group's levels.
        app.MapPost("/api/devices/groups", (DeviceGroupForm form, HttpContext context, DeviceGroups groups, Workflows workflows, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
            {
                return refused;
            }
            var was = groups.Find(form.Id)?.Name;
            var (g, problem) = groups.Save(form.Id, form.Name, form.Parent, ActivityLog.Who(context));
            if (g is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            if (was is null && g.Parent is { } inside)
            {
                workflows.GroupMade(g.Id, inside); // what runs on the group it is inside runs on it too
            }
            log.Record(context, "clients", was is null ? "group.add" : "group.rename", was is null ? $"Made the group {g.Name}" : $"Renamed the group {was} to {g.Name}", "ok",
                was is not null ? null : g.Parent is { } p ? $"Inside {groups.Find(p)?.Name}" : "A group of its own");
            return Results.Ok(new { id = g.Id });
        });

        app.MapPost("/api/devices/groups/{id}/delete", (string id, HttpContext context, DeviceGroups groups, Clients clients, Roles roles, Workflows workflows, DevicePolicies policies, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
            {
                return refused;
            }
            var held = clients.All().Concat(clients.Gone()).Count(c => groups.Of(c) == id);
            var (gone, problem) = groups.Delete(id, held);
            if (gone is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            // No role, workflow or device policy keeps pointing at it. A field or a watched program that was only for it stays, for no computer, and says so.
            roles.ForgetGroup(id);
            workflows.ForgetGroup(id);
            policies.ForgetGroup(id);

            log.Record(context, "clients", "group.delete", $"Deleted the group {gone.Name}");
            return Results.Ok();
        });

        // Moves computers to a group by hand (no group = back where each belongs by itself). It decides who can run code on them, so it needs Confirm it's you,
        // and Change computer groups has to work both where a computer is and where it goes.
        app.MapPost("/api/clients/group", (GroupMoveForm form, HttpContext context, DeviceGroups groups, Clients clients, Confirmations confirm, ActivityLog log, DeviceActivity activity) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsGroups) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var to = string.IsNullOrEmpty(form.Group) ? null : groups.Find(form.Group);
            if (!string.IsNullOrEmpty(form.Group) && to is null)
            {
                return Results.BadRequest(new { error = "That group no longer exists." });
            }
            var why = form.Reason?.Trim() is { Length: > 0 } text ? text : null;
            if (why is { Length: > DeviceGroups.MostReason })
            {
                return Results.BadRequest(new { error = $"The reason can be up to {DeviceGroups.MostReason} characters." });
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>()];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one computer." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsGroups, on) is { } above)
            {
                return above;
            }
            var (roles, who) = (context.RequestServices.GetRequiredService<Roles>(), Who.Of(context.User));
            if (on.FirstOrDefault(c => !roles.Works(who, Permissions.SeatsGroups, groups.Chain(to?.Id ?? DeviceGroups.Auto(c)), DeviceGroups.Change)) is { } into)
            {
                return Results.Json(new { error = $"Your roles cannot put {into.Computer} in {groups.Find(to?.Id ?? DeviceGroups.Auto(into))?.Name}. Moving a computer takes View, run and change in the group it goes to as well." },
                    statusCode: StatusCodes.Status403Forbidden);
            }
            var by = context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context);
            var moved = 0;
            foreach (var c in on)
            {
                var (was, next) = (groups.Of(c), to?.Id ?? DeviceGroups.Auto(c));
                // Back where it would be anyway, with nothing to say why: it follows what it is again.
                var hand = to is not null && (next != DeviceGroups.Auto(c) || why is not null);
                if (was == next && hand == (c.Group is not null) && c.GroupWhy == (hand ? why : null))
                {
                    continue;
                }
                clients.SetGroup(c.Id, hand ? next : null, by, why);
                moved++;
                var (from, into2) = (groups.Find(was)?.Name ?? was, groups.Find(next)?.Name ?? next);
                log.Record(context, "clients", "client.group", was == next ? $"Changed why {c.Computer} is in {into2}" : $"Moved {c.Computer} from {from} to {into2}", "ok", why is null ? null : $"Reason: {why}");
                if (c.Approved is not null)
                {
                    activity.Note(c.Id, DeviceActivity.Task, was == next ? "Group reason changed" : "Group changed", $"{(was == next ? $"{into2}." : $"From {from} to {into2}.")}{(why is null ? "" : $" {why}")}", by);
                }
            }
            return Results.Ok(new { moved });
        });
    }
}

/// <summary>A new group (a name, and the group it goes inside or none), or with an id a new name for one.</summary>
public sealed record DeviceGroupForm(string? Id, string? Name, string? Parent);

/// <summary>Which computers, the group (none for the one each gets by itself) and why.</summary>
public sealed record GroupMoveForm(List<string>? Clients, string? Group, string? Reason);
