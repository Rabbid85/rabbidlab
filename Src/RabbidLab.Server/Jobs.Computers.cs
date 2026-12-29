namespace RabbidLab.Server;

public sealed partial class Jobs
{
    /// <summary>no computers of its own, so only a workflow can run it</summary>
    public static bool Nowhere(IRunsOn target) => target is { Groups.Count: 0, Clients.Count: 0 };

    public (List<string>? Groups, List<string>? Clients) On(JobForm form) => On(form.All, form.Groups, form.Clients);

    /// <summary>what a page picked, minus what's been deleted since</summary>
    public (List<string>? Groups, List<string>? Clients) On(bool all, List<string>? inGroups, List<string>? single)
    {
        if (all)
        {
            return (null, null);
        }

        return (
            [.. (inGroups ?? []).Distinct().Where(id => groups.Find(id) is not null)],
            [.. (single ?? []).Distinct().Where(id => clients.Find(id) is not null)]);
    }

    /// <summary>the approved computers it runs on right now</summary>
    public IReadOnlyList<Client> Targets(IRunsOn target) =>
        [.. clients.All().Where(client => client.Approved is not null && Takes(target, client))];

    public bool Takes(IRunsOn target, Client client) => Picked(target, client) && RunsOn.Matches(target, client);

    private bool Picked(IRunsOn target, Client client) =>
        RunsOn.Everywhere(target) || target.Clients?.Contains(client.Id) == true || InItsGroups(target, client);

    private bool InItsGroups(IRunsOn target, Client client) =>
        target.Groups is { Count: > 0 } picked && groups.Chain(client).Any(picked.Contains);

    /// <summary>how many computers it erases, servers are never touched</summary>
    public int Erases(Job job) => Reimages(job.Steps) ? Erases(Targets(job)) : 0;

    public static int Erases(IEnumerable<Client> computers) => computers.Count(client => Installs.Never(client) is null);

    /// <summary>every group it can touch, the condition doesn't count because its matches change</summary>
    public IReadOnlyList<string> Reaches(IRunsOn target)
    {
        if (RunsOn.Everywhere(target))
        {
            return [.. groups.All().Select(group => group.Id)];
        }

        var picked = (target.Groups ?? []).SelectMany(groups.With);
        var fromComputers = clients.All().Where(client => Picked(target, client)).Select(groups.Of);
        return [.. picked.Concat(fromComputers).Distinct()];
    }

    /// <summary>its groups, minus deleted ones</summary>
    public IReadOnlyList<DeviceGroup> GroupsOf(IRunsOn target) =>
        [.. (target.Groups ?? []).Select(groups.Find).OfType<DeviceGroup>()];

    /// <summary>where it runs, in words</summary>
    public string Where(IRunsOn target)
    {
        if (RunsOn.Everywhere(target))
        {
            return "All computers" + RunsOn.Words(target);
        }

        if (Nowhere(target))
        {
            return "No computers";
        }

        // a group inside another picked one is already covered
        var picked = GroupsOf(target);
        var where = picked.Where(group => picked.All(other => other.Id != group.Parent)).Select(group => group.Name).ToList();

        var single = clients.All()
            .Where(client => client.Approved is not null && Picked(target, client) && !InItsGroups(target, client))
            .Select(client => client.Computer)
            .ToList();
        if (single.Count > 3)
        {
            where.Add($"{single.Count} computers");
        }
        else
        {
            where.AddRange(single);
        }

        if (where.Count > 0)
        {
            return PlainText.Listed(where) + RunsOn.Words(target);
        }

        return target.Clients is { Count: > 0 } ? "(removed computers)" : "(deleted group)";
    }
}
