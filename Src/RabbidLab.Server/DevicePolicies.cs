using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>A device policy: what reaches the computers of the groups that use it. The workflows that run there, what the client does about watched programs, when a computer that stops checking in is alerted on,
/// Ask IT for help with its pictures of the screens, and the uninstall lock.</summary>
public sealed class DevicePolicy
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>The workflows that do not run on its computers. One made later runs until it is unticked here.</summary>
    public List<string> NoWorkflows { get; set; } = [];

    /// <summary>Watched programs: end (look for them, and end the ones set to end), report (look for them, and only report) or off (do not look).</summary>
    public string Watch { get; set; } = DevicePolicies.WatchEnd;

    /// <summary>Minutes without a check-in before Computer stopped checking in is sent for one of its computers; 0 for no alert.</summary>
    public int Offline { get; set; } = 15;

    /// <summary>Whether the client shows Ask IT for help.</summary>
    public bool Help { get; set; } = true;

    /// <summary>Pictures of the screens with a help request: all, ask or never (HelpRequests.PictureModes).</summary>
    public string Pictures { get; set; } = "all";

    /// <summary>Days without this server before the client's uninstall lock releases; 0 for never.</summary>
    public int Unlock { get; set; } = 30;
    public string? By { get; set; }
    public DateTime? Changed { get; set; }
}

public sealed class PoliciesFile
{
    public List<DevicePolicy> Policies { get; set; } = [];

    /// <summary>The policy a group was given, by the group's id. A group with none here uses the one of the group it is inside.</summary>
    public Dictionary<string, string> Uses { get; set; } = [];

    /// <summary>The two policies there are to start with were made, once.</summary>
    public bool Seeded { get; set; }
}

/// <summary>Device policies (policies.json): each group of computers uses one, and a group inside another uses the same until it is given its own. A group of its own that was given none leaves each computer
/// the policy of the group it would be in by itself. A role has a level for each policy (Role.Policies): No access, View, View and edit, or all of it with delete.</summary>
public sealed class DevicePolicies(DataFolder folder, TimeProvider clock, DeviceGroups groups)
{
    public const string WatchEnd = "end";
    public const string WatchReport = "report";
    public const string WatchOff = "off";
    public static readonly string[] WatchModes = [WatchEnd, WatchReport, WatchOff];
    public static readonly int[] OfflineTimes = [0, 5, 15, 30, 60];

    public const int None = 0;
    public const int View = 1;
    public const int Edit = 2;
    public const int Delete = 3;
    public const int Most = 40;
    public const int MostName = 40;
    public const int MostUnlock = 3650;

    public static readonly IReadOnlyList<string> LevelNames = ["No access", "View", "View and edit", "View, edit and delete"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<PoliciesFile> file = folder.Json<PoliciesFile>("policies.json", Json);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Every policy, by name.</summary>
    public IReadOnlyList<DevicePolicy> All()
    {
        lock (file.Gate)
        {
            return [.. Read().Policies.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(Copy)];
        }
    }

    public DevicePolicy? Find(string? id) => id is null ? null : All().FirstOrDefault(p => p.Id == id);

    /// <summary>The policy each group was given, by the group's id.</summary>
    public IReadOnlyDictionary<string, string> Uses()
    {
        lock (file.Gate)
        {
            return new Dictionary<string, string>(Read().Uses);
        }
    }

    /// <summary>The policy a group uses: its own, or the one of the group it is inside. Null for a group of its own that was given none.</summary>
    public DevicePolicy? Of(string group)
    {
        lock (file.Gate)
        {
            return Of(Read(), group) is { } p ? Copy(p) : null;
        }
    }

    /// <summary>The policy a computer gets: its group's, or with none there, the one of the group it would be in by itself.</summary>
    public DevicePolicy For(Client c)
    {
        var (at, auto) = (groups.Of(c), DeviceGroups.Auto(c));
        lock (file.Gate)
        {
            var f = Read();
            return Copy(Of(f, at) ?? Of(f, auto) ?? f.Policies[0]);
        }
    }

    /// <summary>The policies a group's computers can have: the one it uses, or with none, the ones of the four groups computers go into by themselves.</summary>
    public IReadOnlyList<DevicePolicy> Among(string group)
    {
        lock (file.Gate)
        {
            return [.. Among(Read(), group).Select(Copy)];
        }
    }

    /// <summary>What giving a group a policy (or none) would change: each group whose computers' policy is decided by it, with the policies they can have now and would have then.</summary>
    public IReadOnlyList<(string Group, IReadOnlyList<DevicePolicy> Before, IReadOnlyList<DevicePolicy> After)> Would(string group, string? policy)
    {
        lock (file.Gate)
        {
            var f = Read();
            var next = new PoliciesFile { Policies = f.Policies, Uses = new(f.Uses) };
            if (policy is null)
            {
                next.Uses.Remove(group);
            }
            else
            {
                next.Uses[group] = policy;
            }
            return [.. groups.With(group).Where(g => g == group || !f.Uses.ContainsKey(g))
                .Select(g => (g, (IReadOnlyList<DevicePolicy>) [.. Among(f, g).Select(Copy)], (IReadOnlyList<DevicePolicy>) [.. Among(next, g).Select(Copy)]))];
        }
    }

    /// <summary>The first time: the two policies there are to start with, both set as the lab-wide settings from before policies were (like), one used by Servers and one by Workstations.</summary>
    public void Seed(DevicePolicy like)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (!f.Seeded)
            {
                Start(f, like);
            }
        }
    }

    /// <summary>Makes a policy as a copy of another. No group uses it until it is given to one.</summary>
    public (DevicePolicy? Policy, string? Problem) Create(string? name, string? from, string by, string? make = null)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (Named(f, null, name) is { } problem)
            {
                return (null, problem);
            }
            if (f.Policies.Count >= Most)
            {
                return (null, $"You can have up to {Most} device policies.");
            }
            if (f.Policies.FirstOrDefault(p => p.Id == from) is not { } source)
            {
                return (null, "The policy to copy no longer exists.");
            }
            var made = Copy(source);
            (made.Id, made.Name, made.By, made.Changed) = (make ?? NewId(), name!.Trim(), by, Now);
            f.Policies.Add(made);
            file.Save(f);
            return (Copy(made), null);
        }
    }

    /// <summary>Changes a policy: change is given the stored policy and says why not, or null when it changed it.</summary>
    public (DevicePolicy? Policy, string? Problem) Change(string id, Func<DevicePolicy, string?> change, string by)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (f.Policies.FirstOrDefault(p => p.Id == id) is not { } p)
            {
                return (null, Gone);
            }
            var next = Copy(p);
            if (change(next) is { } problem)
            {
                return (null, problem);
            }
            if (next.Name != p.Name && Named(f, id, next.Name) is { } taken)
            {
                return (null, taken);
            }
            (next.Name, next.By, next.Changed) = (next.Name.Trim(), by, Now);
            f.Policies[f.Policies.IndexOf(p)] = next;
            file.Save(f);
            return (Copy(next), null);
        }
    }

    /// <summary>Deletes a policy no group uses.</summary>
    public (DevicePolicy? Policy, string? Problem) Remove(string id)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (f.Policies.FirstOrDefault(p => p.Id == id) is not { } gone)
            {
                return (null, Gone);
            }
            var all = groups.All();
            if (f.Uses.Where(u => u.Value == id).Select(u => all.FirstOrDefault(g => g.Id == u.Key)?.Name).OfType<string>().ToList() is { Count: > 0 } used)
            {
                return (null, $"{gone.Name} is used by {string.Join(", ", used)}. Give {(used.Count == 1 ? "that group" : "those groups")} another policy first.");
            }
            f.Policies.Remove(gone);
            file.Save(f);
            return (gone, null);
        }
    }

    /// <summary>Gives a group a policy, or none: a group inside another then uses that one's again, and a group of its own leaves each computer what it would get by itself. Why not, or null.</summary>
    public string? Use(string group, string? policy)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (groups.Find(group) is not { } g)
            {
                return "That group no longer exists.";
            }
            if (policy is null)
            {
                if (g.Id is DeviceGroups.Servers or DeviceGroups.Workstations)
                {
                    return $"{g.Name} always has a policy: a computer in a group that has none gets the one of the group it would be in by itself.";
                }
                f.Uses.Remove(group);
            }
            else if (f.Policies.All(p => p.Id != policy))
            {
                return Gone;
            }
            else
            {
                f.Uses[group] = policy;
            }
            file.Save(f);
            return null;
        }
    }

    /// <summary>The longest any policy a group uses keeps the uninstall lock without this server, in days; 0 when one of them never releases it.</summary>
    public int LongestLock()
    {
        lock (file.Gate)
        {
            var f = Read();
            var used = f.Policies.Where(p => f.Uses.ContainsValue(p.Id)).Select(p => p.Unlock).ToList();
            return used.Contains(0) ? 0 : used.Max();
        }
    }

    /// <summary>A deleted group uses no policy.</summary>
    public void ForgetGroup(string id) => Forget(f => f.Uses.Remove(id));

    /// <summary>A deleted workflow leaves every policy.</summary>
    public void ForgetWorkflow(string id) => Forget(f => f.Policies.Count(p => p.NoWorkflows.Remove(id)) > 0);

    private const string Gone = "That policy no longer exists.";

    private void Forget(Func<PoliciesFile, bool> forget)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (forget(f))
            {
                file.Save(f);
            }
        }
    }

    // Under the lock: the file, with its two starting policies made the first time, and Servers and Workstations never without one.
    private PoliciesFile Read()
    {
        var f = file.Read();
        if (!f.Seeded)
        {
            Start(f, new DevicePolicy());
        }
        foreach (var top in new[] { DeviceGroups.Servers, DeviceGroups.Workstations }.Where(top => !f.Uses.TryGetValue(top, out var id) || f.Policies.All(p => p.Id != id)))
        {
            f.Uses[top] = f.Policies[0].Id;
        }
        return f;
    }

    private void Start(PoliciesFile f, DevicePolicy like)
    {
        foreach (var (id, name) in new[] { (DeviceGroups.Servers, "Servers"), (DeviceGroups.Workstations, "Workstations") })
        {
            var p = Copy(like);
            (p.Id, p.Name, p.By, p.Changed) = (id, name, Product.Title, Now);
            f.Policies.Add(p);
            f.Uses[id] = id;
        }
        f.Seeded = true;
        file.Save(f);
    }

    private DevicePolicy? Of(PoliciesFile f, string group) =>
        groups.Chain(group).Select(g => f.Uses.TryGetValue(g, out var id) ? f.Policies.FirstOrDefault(p => p.Id == id) : null).FirstOrDefault(p => p is not null);

    private List<DevicePolicy> Among(PoliciesFile f, string group) => Of(f, group) is { } p ? [p]
        : [.. new[] { DeviceGroups.Servers, DeviceGroups.Controllers, DeviceGroups.Workstations, DeviceGroups.Laptops }.Select(g => Of(f, g)).OfType<DevicePolicy>().DistinctBy(x => x.Id)];

    private static string? Named(PoliciesFile f, string? id, string? name)
    {
        var n = name?.Trim() ?? "";
        return n.Length is 0 or > MostName || n.Any(char.IsControl) ? $"Enter a policy name of up to {MostName} characters."
            : f.Policies.Any(p => p.Id != id && string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase)) ? $"A policy named {n} already exists." : null;
    }

    private static DevicePolicy Copy(DevicePolicy p) => new()
    {
        Id = p.Id, Name = p.Name, NoWorkflows = [.. p.NoWorkflows], Watch = p.Watch, Offline = p.Offline, Help = p.Help, Pictures = p.Pictures, Unlock = p.Unlock, By = p.By, Changed = p.Changed,
    };

    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();

    // --- What a policy sets, in words ---

    public static string WatchWords(string mode) => mode switch { WatchReport => "Look for them, and only report", WatchOff => "Do not look for them", _ => "Look for them, and end the ones set to end" };

    public static string OfflineWords(int minutes) => minutes switch { 0 => "No alert", 60 => "After 1 hour", _ => $"After {minutes} minutes" };

    public static string PictureWords(string mode) => mode switch { "ask" => "Only if they tick it", "never" => "Never", _ => "Every screen" };

    public static string UnlockWords(int days) => days == 0 ? "Never released" : $"Released after {days} days offline";

    // --- Who may see and change a policy ---

    /// <summary>The highest level any of someone's roles has for a policy.</summary>
    public static int Level(HttpContext context, string policy) => context.RequestServices.GetRequiredService<Roles>().PolicyBest(Who.Of(context.User), policy);

    /// <summary>The policies settings from before there were any: both starting policies are made like them. Run at start.</summary>
    public static void FromSettings(IServiceProvider services)
    {
        var help = services.GetRequiredService<HelpRequests>().Read();
        var (policies, clients) = (services.GetRequiredService<DevicePolicies>(), services.GetRequiredService<Clients>());
        policies.Seed(new DevicePolicy
        {
            Unlock = clients.UnlockAfterDays,
            Help = help.On, Pictures = HelpRequests.PictureModes.Contains(help.Pictures) ? help.Pictures : "all",
            Offline = services.GetRequiredService<Alerts>().Rule("seat.offline").Limit is var limit && OfflineTimes.Contains(limit) && limit > 0 ? limit : 15,
        });
        clients.UnlockAfterDays = policies.LongestLock();
    }
}

/// <summary>/api/devices/policies: the policies, making, changing and deleting them, and which policy a group uses.</summary>
public static class PoliciesApi
{
    public static void MapPoliciesApi(this WebApplication app)
    {
        // The policies someone's roles let them see, with what each sets, the groups that use it and how many of the computers they may see get it. People who see roles get every policy's name, to set a role's level for it.
        app.MapGet("/api/devices/policies", (HttpContext context, DevicePolicies policies, DeviceGroups groups, Clients clients, Roles roles, Workflows workflows, Jobs jobs, Alerts alerts) =>
        {
            var named = Access.Can(context, Permissions.AccessView);
            if (!Access.Can(context, Permissions.SeatsView) && !named)
            {
                return Access.NotAllowed();
            }
            var who = Who.Of(context.User);
            var all = groups.All();
            var uses = policies.Uses();
            var seen = clients.All().Where(c => DeviceGroups.Sees(context, c)).ToList();
            var got = seen.GroupBy(c => policies.For(c).Id).ToDictionary(g => g.Key, g => g.Count());
            var held = seen.GroupBy(groups.Of).ToDictionary(g => g.Key, g => g.Count());
            var gets = all.ToDictionary(g => g.Id, g => policies.Of(g.Id)?.Id);
            var list = policies.All().Select(p => (Policy: p, Mine: roles.PolicyBest(who, p.Id))).Where(x => x.Mine > DevicePolicies.None || named).ToList();
            var offline = alerts.Rule("seat.offline");
            return Results.Ok(new
            {
                levels = DevicePolicies.LevelNames,
                canMake = Access.Can(context, Permissions.SeatsView) && roles.PolicyNew(who) >= DevicePolicies.Edit,
                // Computer stopped checking in itself: whether it is on, and where it goes. A policy only sets after how long.
                alert = new { on = offline.On, to = alerts.ChannelNames(offline.To) },
                policies = list.Select(x => x.Mine == DevicePolicies.None ? (object) new { id = x.Policy.Id, name = x.Policy.Name, mine = x.Mine } : new
                {
                    id = x.Policy.Id, name = x.Policy.Name, mine = x.Mine, watch = x.Policy.Watch, offline = x.Policy.Offline, help = x.Policy.Help, pictures = x.Policy.Pictures, unlock = x.Policy.Unlock,
                    off = x.Policy.NoWorkflows, by = x.Policy.By, changed = x.Policy.Changed, computers = got.GetValueOrDefault(x.Policy.Id),
                    // The groups it was given to, and every group whose computers get it.
                    groups = all.Where(g => uses.GetValueOrDefault(g.Id) == x.Policy.Id).Select(g => g.Id),
                    reach = all.Where(g => gets[g.Id] == x.Policy.Id).Select(g => g.Id),
                }),
                // A group's own policy, and the one its computers get. Neither: each computer gets the policy of the group it would be in by itself.
                groups = all.Select(g => new { id = g.Id, name = g.Name, parent = g.Parent, computers = held.GetValueOrDefault(g.Id), policy = uses.GetValueOrDefault(g.Id), gets = gets[g.Id] }),
                workflows = list.All(x => x.Mine == DevicePolicies.None) ? null : workflows.All().Select(w => new
                {
                    id = w.Id, name = w.Name, on = w.On, when = w.When, below = w.Below, jobs = workflows.JobNames(w.Steps), where = jobs.Where(w),
                    groups = RunsOn.Everywhere(w) ? null : jobs.Reaches(w), // the groups with computers that can start it; none of it means every group
                }),
            });
        });

        // A new policy, as a copy of one they can see. Whoever may edit policies made later may make one.
        app.MapPost("/api/devices/policies", (PolicyNewForm form, HttpContext context, DevicePolicies policies, Roles roles, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsView) is { } refused)
            {
                return refused;
            }
            if (roles.PolicyNew(Who.Of(context.User)) < DevicePolicies.Edit)
            {
                return Above("Your roles cannot make device policies. That takes View and edit for new policies.");
            }
            if (form.From is null || DevicePolicies.Level(context, form.From) < DevicePolicies.View)
            {
                return Results.BadRequest(new { error = "The policy to copy no longer exists." });
            }
            var (made, problem) = policies.Create(form.Name, form.From, ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "policy.add", $"Made the device policy {made.Name}", "ok", $"A copy of {policies.Find(form.From)?.Name}. No group uses it yet.");
            return Results.Ok(new { id = made.Id });
        });

        // Changes one or more parts of a policy. Its computers follow at their next check-in.
        app.MapPost("/api/devices/policies/{id}", (string id, PolicyForm form, HttpContext context, DevicePolicies policies, DeviceGroups groups, Workflows workflows, Clients clients, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsView) is { } refused)
            {
                return refused;
            }
            if (policies.Find(id) is not { } was || DevicePolicies.Level(context, id) < DevicePolicies.View)
            {
                return NotThere();
            }
            if (DevicePolicies.Level(context, id) < DevicePolicies.Edit)
            {
                return Above($"Your roles can view {was.Name} and cannot change it.");
            }
            // Watched programs are changed by whoever may change the list itself, and only after confirming.
            if (form.Watch is { } watch && watch != was.Watch)
            {
                if (!DevicePolicies.WatchModes.Contains(watch))
                {
                    return Results.BadRequest(new { error = "Watched programs is end, report or off." });
                }
                if (!Access.Can(context, Permissions.SeatsWatch))
                {
                    return Above("What a policy does about watched programs is changed by someone whose roles include Change watched programs.");
                }
                if (confirm.Refuse(context) is { } unconfirmed)
                {
                    return unconfirmed;
                }
            }
            // A workflow is ticked or unticked by whoever manages workflows. Making it run takes being able to do its steps by hand on those computers, and confirming.
            var flow = form.Workflow is null ? null : workflows.Find(form.Workflow);
            if (form.Workflow is not null)
            {
                if (flow is null || form.Runs is null)
                {
                    return Results.BadRequest(new { error = "That workflow no longer exists." });
                }
                if (!Access.Can(context, Permissions.Workflows))
                {
                    return Above("Which workflows a policy runs is changed by someone whose roles include Manage workflows.");
                }
                if (form.Runs == true && was.NoWorkflows.Contains(flow.Id))
                {
                    var reached = groups.All().Where(g => policies.Among(g.Id).Any(p => p.Id == id)).Select(g => g.Id).ToList();
                    if (!DevicesApi.Reaches(context, flow, reached))
                    {
                        return Above($"The workflow {flow.Name} would run on computers where your roles cannot run its steps. Someone whose roles can may tick it.");
                    }
                    if (confirm.Refuse(context) is { } unconfirmed)
                    {
                        return unconfirmed;
                    }
                }
            }
            var (now, problem) = policies.Change(id, p =>
            {
                if (form.Offline is { } minutes && !DevicePolicies.OfflineTimes.Contains(minutes))
                {
                    return "Select one of the listed times.";
                }
                if (form.Pictures is { } pictures && !HelpRequests.PictureModes.Contains(pictures))
                {
                    return "Pictures of the screens is all, ask or never.";
                }
                if (form.Unlock is < 0 or > DevicePolicies.MostUnlock)
                {
                    return "The uninstall lock is released after 1 to 3650 days offline, or never.";
                }
                (p.Name, p.Watch, p.Offline, p.Help, p.Pictures, p.Unlock) = (form.Name ?? p.Name, form.Watch ?? p.Watch, form.Offline ?? p.Offline, form.Help ?? p.Help, form.Pictures ?? p.Pictures, form.Unlock ?? p.Unlock);
                if (flow is not null)
                {
                    p.NoWorkflows.Remove(flow.Id);
                    if (form.Runs == false)
                    {
                        p.NoWorkflows.Add(flow.Id);
                    }
                }
                return null;
            }, ActivityLog.Who(context));
            if (now is null)
            {
                return problem == "That policy no longer exists." ? NotThere() : Results.BadRequest(new { error = problem });
            }
            List<string> said = [];
            void Moved(bool moved, string words)
            {
                if (moved)
                {
                    said.Add(words);
                }
            }
            Moved(was.Watch != now.Watch, $"Watched programs: {DevicePolicies.WatchWords(now.Watch)}.");
            Moved(was.Offline != now.Offline, $"Alert when a computer stops checking in: {DevicePolicies.OfflineWords(now.Offline)}.");
            Moved(was.Help != now.Help, $"Ask IT for help: {(now.Help ? "shown in the client" : "not shown")}.");
            Moved(was.Pictures != now.Pictures, $"Pictures of the screens: {DevicePolicies.PictureWords(now.Pictures)}.");
            Moved(was.Unlock != now.Unlock, $"Uninstall lock: {DevicePolicies.UnlockWords(now.Unlock)}.");
            Moved(flow is not null && was.NoWorkflows.Contains(flow.Id) != now.NoWorkflows.Contains(flow.Id), $"The workflow {flow?.Name} {(form.Runs == true ? "runs" : "no longer runs")} on its computers.");
            if (was.Name != now.Name)
            {
                log.Record(context, "clients", "policy.rename", $"Renamed the device policy {was.Name} to {now.Name}");
            }
            if (said.Count > 0)
            {
                log.Record(context, "clients", "policy.change", $"Changed the device policy {now.Name}", "ok", string.Join(" ", said));
            }
            clients.UnlockAfterDays = policies.LongestLock(); // what the installer says of the clients left behind when this server is removed
            return Results.Ok();
        });

        app.MapPost("/api/devices/policies/{id}/delete", (string id, HttpContext context, DevicePolicies policies, Roles roles, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsView) is { } refused)
            {
                return refused;
            }
            if (policies.Find(id) is not { } was || DevicePolicies.Level(context, id) < DevicePolicies.View)
            {
                return NotThere();
            }
            if (DevicePolicies.Level(context, id) < DevicePolicies.Delete)
            {
                return Above($"Your roles cannot delete {was.Name}. That takes View, edit and delete.");
            }
            var (gone, problem) = policies.Remove(id);
            if (gone is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            roles.ForgetPolicy(id);
            log.Record(context, "clients", "policy.delete", $"Deleted the device policy {gone.Name}");
            return Results.Ok();
        });

        // Gives a group a policy, or none. Everything the policy sets reaches the group's computers at once, so it takes View and edit on the policy it gets and on every policy its computers have now,
        // what changing each part takes, and confirming.
        app.MapPost("/api/devices/policies/use", (PolicyUseForm form, HttpContext context, DevicePolicies policies, DeviceGroups groups, Workflows workflows, Jobs jobs, Clients clients, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsView) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (groups.Find(form.Group) is not { } group)
            {
                return Results.BadRequest(new { error = "That group no longer exists." });
            }
            var to = string.IsNullOrEmpty(form.Policy) ? null : policies.Find(form.Policy);
            if (!string.IsNullOrEmpty(form.Policy) && (to is null || DevicePolicies.Level(context, to.Id) < DevicePolicies.View))
            {
                return NotThere();
            }
            var would = policies.Would(group.Id, to?.Id);
            if (would.SelectMany(w => w.Before.Concat(w.After)).Append(to).OfType<DevicePolicy>().DistinctBy(p => p.Id).FirstOrDefault(p => DevicePolicies.Level(context, p.Id) < DevicePolicies.Edit) is { } beyond)
            {
                return Above(DevicePolicies.Level(context, beyond.Id) == DevicePolicies.None ? $"{group.Name} has a policy your roles cannot see, so its policy is not yours to change."
                    : $"Your roles can view {beyond.Name} and cannot change it. Giving a group another policy takes View and edit on the one it gets and on the one it has.");
            }
            foreach (var (at, before, after) in would)
            {
                var name = groups.Find(at)?.Name ?? group.Name;
                if (before.Concat(after).Select(p => p.Watch).Distinct().Count() > 1 && !Access.Can(context, Permissions.SeatsWatch))
                {
                    return Above($"This changes what the clients in {name} do about watched programs. That takes Change watched programs.");
                }
                // A workflow that could start running there: it is for computers in the group, a policy it would get runs it, and a policy it has now does not.
                var starts = workflows.All().FirstOrDefault(w => jobs.Reaches(w).Contains(at) && after.Any(p => !p.NoWorkflows.Contains(w.Id)) && before.Any(p => p.NoWorkflows.Contains(w.Id))
                    && !DevicesApi.Reaches(context, w, [at]));
                if (starts is not null)
                {
                    return Above($"The workflow {starts.Name} would start running on computers in {name}, where your roles cannot run its steps.");
                }
            }
            var had = policies.Of(group.Id);
            if (policies.Use(group.Id, to?.Id) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            clients.UnlockAfterDays = policies.LongestLock();
            var inside = group.Parent is null ? null : groups.Find(group.Parent)?.Name;
            log.Record(context, "clients", "policy.use", to is not null ? $"Gave {group.Name} the device policy {to.Name}" : $"{group.Name} no longer has a device policy of its own", "ok",
                $"{(had is null ? "Before: what each computer gets by itself." : $"Before: {had.Name}.")}{(to is not null ? "" : inside is not null ? $" It uses the same as {inside} again." : " Each computer in it gets the policy of the group it would be in by itself.")}");
            return Results.Ok();
        });
    }

    private static IResult NotThere() => Results.NotFound(new { error = "That policy no longer exists." });

    private static IResult Above(string why) => Results.Json(new { error = why }, statusCode: StatusCodes.Status403Forbidden);
}

/// <summary>A new policy: its name, and the policy it is a copy of.</summary>
public sealed record PolicyNewForm(string? Name, string? From);

/// <summary>What to change about a policy; what is left out stays. A workflow goes with whether it runs.</summary>
public sealed record PolicyForm(string? Name = null, string? Watch = null, int? Offline = null, bool? Help = null, string? Pictures = null, int? Unlock = null, string? Workflow = null, bool? Runs = null);

/// <summary>A group and the policy it is to use (none: the same as the group it is inside, or what each computer gets by itself).</summary>
public sealed record PolicyUseForm(string? Group, string? Policy);
