using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private const string NoGroupRights = "does not have permission to change";
    private const int MostProblems = 5; // named in one answer

    // everyone's primary group is one of these, unless somebody changed it
    private static readonly long[] DefaultPrimaryGroups =
    [
        513, // Domain Users
        514, // Domain Guests
        515, // Domain Computers
        516, // Domain Controllers
        521, // Read-only Domain Controllers
    ];

    public async Task<(List<AdGroup> Groups, bool More)> Groups(string? search, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var filter = $"(&(objectCategory=group){MatchFilter(search, "cn", "sAMAccountName", "description")})";
        var (rows, more) = await Search(ad, new AdQuery(ad.BaseDn, filter, GroupAttributes));

        // only the full list shows how many are in it
        var primary = string.IsNullOrWhiteSpace(search) && rows.Count > 0 ? await CountPrimaryMembers(ad, rows) : [];
        var groups = rows
            .Select(row => WithPrimaryMembers(ToGroup(ad, row), Rid(row) is { } rid ? primary.GetValueOrDefault(rid) : 0))
            .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (groups, more);
    }

    public async Task<(List<AdMember> Members, bool More)> Members(string group, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var dn = CheckDomain(group, ad.BaseDn);
        var row = (await ad.Connection.Find(dn, "(objectClass=group)", false, ["objectSid"], 1, stop)).FirstOrDefault()
            ?? throw new ToolProblem("The group no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        CheckReach(row.Dn);

        var filter = $"(memberOf={Ldap.EscapeFilter(row.Dn)})";
        if (Rid(row) is { } rid)
        {
            filter = $"(|{filter}(primaryGroupID={rid}))";
        }

        var rows = await ad.FindAll(filter, MemberAttributes);
        return (ToMembers(rows, ad.BaseDn), rows.Count >= Limit);
    }

    public async Task<AdGroup> CreateGroup(NewAdGroup form, CancellationToken stop)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > 64 || name.IndexOfAny(AccountOrder.NotInNames) >= 0 || name.EndsWith('.'))
        {
            throw new ToolProblem("Group names can be up to 64 characters and cannot contain \" / \\ [ ] : ; | = , + * ? < > or @.");
        }

        CheckNotInRole(name, isGroup: true);
        using var ad = await OpenSession(stop);
        var ou = await FindPlaceForNew(ad, form.Ou, NewGroupsPlace(ad.Setup));
        CheckMayCreateIn(ad, ou, "groups");
        CheckReach(ou);
        if (await IsTaken(ad, name))
        {
            throw new ToolProblem($"An object named {name} already exists in {ad.Domain}.");
        }

        var dn = $"CN={Ldap.Escape(name)},{ou}";
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["group"],
            ["sAMAccountName"] = [name],
            ["groupType"] = [ToText(GroupTypeOf(form))],
        };
        AddFilled(attributes, "description", form.Description);

        try
        {
            await ad.Connection.Add(dn, attributes, stop);
        }
        catch (LdapRefused e) when (e.Code == LdapRefused.EntryExists)
        {
            throw new ToolProblem($"An object named {name} already exists in {ad.PathOf(ou)}.");
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account));
        }

        var row = await ad.Read(dn, GroupAttributes) ?? throw new ToolProblem($"{name} was created, but could not be read back.");
        NoteCreate(row, "group", new ChangeStep("Group", ["None"], [$"{name} in {ad.PlaceName(ou)}"]));
        return ToGroup(ad, row);
    }

    public async Task<string?> ChangeMembers(string group, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var row = await FindChangeableGroup(ad, group);
        var (added, addProblem) = await ChangeMembersOf(ad, row.Dn, LdapChange.Add, add);
        var (removed, removeProblem) = await ChangeMembersOf(ad, row.Dn, LdapChange.Delete, remove);
        NoteMembers(row, added, removed);

        var problems = new[] { addProblem, removeProblem }.OfType<string>().Distinct().ToList();
        return problems.Count == 0 ? null : string.Join("; ", problems) + ".";
    }

    public async Task DeleteGroup(string group, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var row = await FindChangeableGroup(ad, group);
        if (ToGroup(ad, row) is { Protected: true } or { System: true })
        {
            throw new ToolProblem($"{Ldap.Name(row.Dn)} is a built-in or protected Active Directory group and cannot be deleted.");
        }

        await DeleteObject(ad, row, "group");
    }

    // 2 global, 4 domain local, 8 universal, the top bit makes it a security group
    private static int GroupTypeOf(NewAdGroup form)
    {
        var scope = form.Scope?.ToLowerInvariant() switch
        {
            "universal" => 8,
            "local" => 4,
            _ => 2,
        };
        return form.Security ? scope | unchecked((int) 0x80000000) : scope;
    }

    // the member attribute leaves out everyone who has it as their primary group
    private static async Task<Dictionary<long, int>> CountPrimaryMembers(AdSession ad, List<LdapRow> groups)
    {
        var isDefault = string.Concat(DefaultPrimaryGroups.Select(rid => $"(!(primaryGroupID={rid}))"));
        var others = await ad.FindAll($"(&(primaryGroupID=*){isDefault})", "primaryGroupID");
        var counts = others
            .Select(row => row.Number("primaryGroupID"))
            .OfType<long>()
            .CountBy(rid => rid)
            .ToDictionary();

        foreach (var rid in groups.Select(Rid).OfType<long>().Intersect(DefaultPrimaryGroups))
        {
            counts[rid] = (await ad.FindAll($"(primaryGroupID={rid})", "cn")).Count;
        }

        return counts;
    }

    private static AdGroup WithPrimaryMembers(AdGroup group, int count) =>
        group with { Members = group.Members + count, MoreMembers = group.MoreMembers || count >= Limit };

    // no rights on the group is the answer for all of them, any other no is about that one member
    private static async Task<(List<string> Changed, string? Problem)> ChangeMembersOf(
        AdSession ad,
        string group,
        LdapChange change,
        IReadOnlyList<string> members)
    {
        var changed = new List<string>();
        var problems = new List<string>();
        foreach (var name in CleanNames(members))
        {
            var member = CheckDomain(name, ad.BaseDn);
            var (isChanged, refused) = await SetMember(ad, group, member, change);
            if (isChanged)
            {
                changed.Add(member);
            }

            if (refused is not null)
            {
                problems.Add(DescribeRefusal(refused, $"{ad.Account} {NoGroupRights} {Ldap.Name(group)}", member));
            }

            if (refused is { Code: LdapRefused.InsufficientRights })
            {
                break;
            }
        }

        return (changed, FirstOf(problems));
    }

    private static string? FirstOf(List<string> problems)
    {
        var more = problems.Count - MostProblems;
        var text = string.Join("; ", problems.Take(MostProblems));
        return problems.Count == 0 ? null : text + (more > 0 ? $"; and {more} more" : "");
    }

    private static string DescribeRefusal(LdapRefused refused, string noRights, string dn) =>
        refused.Code == LdapRefused.InsufficientRights ? noRights : $"{Ldap.Name(dn)}: {refused.Message}";

    private static async Task<(bool IsChanged, LdapRefused? Refused)> SetMember(
        AdSession ad,
        string group,
        string member,
        LdapChange change)
    {
        try
        {
            await ad.Connection.Modify(group, [new LdapMod(change, "member", member)], ad.Stop);
            return (true, null);
        }
        catch (LdapRefused e) when (IsNothingToDo(e, change))
        {
            return (false, null);
        }
        catch (LdapRefused e)
        {
            return (false, e);
        }
    }

    // already in it, or already out
    private static bool IsNothingToDo(LdapRefused e, LdapChange change) =>
        change == LdapChange.Add
            ? e.Code is LdapRefused.AttributeExists or LdapRefused.EntryExists
            : e.Code is LdapRefused.NoSuchAttribute or LdapRefused.Unwilling;

    private static async Task<string?> ChangeGroupsOf(
        AdSession ad,
        LdapRow row,
        string kind,
        IEnumerable<string> add,
        IEnumerable<string> remove)
    {
        var (added, addProblem) = await AddToGroups(ad, row.Dn, add);
        var (removed, removeProblem) = await RemoveFromGroups(ad, row.Dn, remove);
        NoteGroups(row, kind, added, removed);

        var problems = new[] { addProblem, removeProblem }.OfType<string>().ToList();
        return problems.Count == 0 ? null : string.Join(" ", problems);
    }

    private static async Task<(List<string> Changed, string? Problem)> AddToGroups(AdSession ad, string dn, IEnumerable<string> groups)
    {
        var (changed, problems) = await ChangeInGroups(ad, dn, LdapChange.Add, groups);
        return (changed, problems.Count == 0 ? null : $"Could not add to all groups: {string.Join("; ", problems)}.");
    }

    private static async Task<(List<string> Changed, string? Problem)> RemoveFromGroups(AdSession ad, string dn, IEnumerable<string> groups)
    {
        var (changed, problems) = await ChangeInGroups(ad, dn, LdapChange.Delete, groups);
        return (changed, problems.Count == 0 ? null : $"Could not remove from all groups: {string.Join("; ", problems)}.");
    }

    // every group is its own check, one no doesn't stop the others
    private static async Task<(List<string> Changed, List<string> Problems)> ChangeInGroups(
        AdSession ad,
        string dn,
        LdapChange change,
        IEnumerable<string> groups)
    {
        var changed = new List<string>();
        var problems = new List<string>();
        foreach (var name in CleanNames(groups))
        {
            try
            {
                var group = await FindChangeableGroup(ad, name);
                var (isChanged, refused) = await SetMember(ad, group.Dn, dn, change);
                if (refused is not null)
                {
                    problems.Add(DescribeRefusal(refused, $"the service account {NoGroupRights} {Ldap.Name(name)}", name));
                }

                if (isChanged)
                {
                    changed.Add(group.Dn);
                }
            }
            catch (ToolProblem e)
            {
                problems.Add(e.Message.TrimEnd('.'));
            }
        }

        return (changed, problems);
    }
}
