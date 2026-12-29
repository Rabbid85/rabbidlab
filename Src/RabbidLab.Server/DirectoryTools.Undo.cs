using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools : IDirectoryUndo
{
    private const string CannotUndo = "This change cannot be undone.";

    public async Task<string> Undo(Change change, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        if (change.Steps.Any(step => step.Undo?.Kind == "restore"))
        {
            return await UndoDelete(ad, change);
        }

        var name = change.Object.Name;
        var row = await FindChanged(ad, change)
            ?? throw new ToolProblem($"{name} no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        CheckScope(ad, row.Dn);
        await CheckRank(ad, row.Dn);

        // all of it or none of it
        foreach (var step in change.Steps)
        {
            if (await FindLaterChange(ad, row, name, step) is { } problem)
            {
                throw new ToolProblem(problem, StatusCodes.Status409Conflict);
            }
        }

        ChangeNote.Current?.On(ToChanged(row, change.Object.Kind));
        var dn = row.Dn;
        foreach (var step in Enumerable.Reverse(change.Steps))
        {
            dn = await UndoStep(ad, dn, step.Undo!);
            ChangeNote.Current?.Step(new ChangeStep(step.Label, step.After, step.Before));
        }

        if (!string.Equals(dn, row.Dn, StringComparison.OrdinalIgnoreCase))
        {
            ChangeNote.Current?.At(dn, FindRename(change)?.Before.FirstOrDefault());
        }

        return DescribeUndo(change);
    }

    // by GUID when we have it, it may have moved since
    private static async Task<LdapRow?> FindChanged(AdSession ad, Change change)
    {
        string[] attributes =
        [
            "objectClass",
            "cn",
            "displayName",
            "sAMAccountName",
            "objectGUID",
            "userAccountControl",
            "pwdLastSet",
            .. change.Steps.Select(step => step.Undo?.Attribute).OfType<string>(),
        ];
        attributes = [.. attributes.Distinct(StringComparer.OrdinalIgnoreCase)];

        return Guid.TryParse(change.Object.Guid, out var id)
            ? await ad.FindFirst(GuidFilter(id), attributes)
            : await ad.Read(CheckDomain(change.Object.Dn, ad.BaseDn), attributes);
    }

    private static string GuidFilter(Guid id) => $"(objectGUID={string.Concat(id.ToByteArray().Select(value => $"\\{value:x2}"))})";

    private static async Task<bool> IsMember(AdSession ad, string group, string member)
    {
        var filter = $"(member={ActiveDirectory.Escape(member)})";
        return (await ad.Connection.Find(group, filter, false, ["cn"], 1, ad.Stop)).Count > 0;
    }

    // somebody touched it after us, says what they did, null when it's still ours
    private static async Task<string?> FindLaterChange(AdSession ad, LdapRow row, string name, ChangeStep step)
    {
        var undo = step.Undo ?? throw new ToolProblem(CannotUndo);
        var again = $"{name}'s {step.Label} option was changed again since.";
        switch (undo.Kind)
        {
            case "set":
                return FindLaterValue(row, name, step.Label, undo);
            case "bit":
                var isSet = (AccountFlagsOf(row) & undo.Bit) != 0;
                if (isSet != undo.On)
                {
                    return null;
                }

                return undo.Bit == Disabled ? $"{name} was {(undo.On ? "disabled" : "enabled")} again since." : again;
            case AccountOptions.MustChange:
                return row.Number("pwdLastSet") == 0 == undo.On ? again : null;
            case AccountOptions.CannotChange:
                var dacl = await ReadPermissions(ad, row.Dn, name);
                return Dacl.CannotChangePassword(dacl) == undo.On ? again : null;
            case "groups":
                return await FindLaterGroups(ad, row.Dn, name, undo);
            case "members":
                return await FindLaterMembers(ad, row.Dn, name, undo);
            case "place":
                if (!string.Equals(row.Dn, undo.Now?.FirstOrDefault(), StringComparison.OrdinalIgnoreCase))
                {
                    return $"{name} was moved or renamed again since. It is now in {ad.PlaceName(Ldap.Parent(row.Dn))}.";
                }

                CheckScope(ad, undo.Parent!);
                return null;
            default:
                throw new ToolProblem(CannotUndo);
        }
    }

    private static string? FindLaterValue(LdapRow row, string name, string label, StepUndo undo)
    {
        var values = row.Texts(undo.Attribute!).ToList();
        if (IsSame(undo.Attribute!, values, undo.Now ?? []))
        {
            return null;
        }

        if (values.Count == 0)
        {
            return $"{name}'s {label} was cleared since.";
        }

        var shown = string.Join(", ", values.Select(value => ShowValue(undo.Attribute!, value)));
        return $"{name}'s {label} was changed again since. Undo would overwrite {shown}.";
    }

    private static async Task<string?> FindLaterGroups(AdSession ad, string dn, string name, StepUndo undo)
    {
        foreach (var group in undo.Remove ?? [])
        {
            await FindChangeableGroup(ad, group);
            if (!await IsMember(ad, group, dn))
            {
                return $"{name} was removed from {Ldap.Name(group)} since.";
            }
        }

        foreach (var group in undo.Add ?? [])
        {
            await FindChangeableGroup(ad, group);
            if (await IsMember(ad, group, dn))
            {
                return $"{name} was added to {Ldap.Name(group)} again since.";
            }
        }

        return null;
    }

    private static async Task<string?> FindLaterMembers(AdSession ad, string group, string name, StepUndo undo)
    {
        foreach (var member in undo.Remove ?? [])
        {
            if (!await IsMember(ad, group, member))
            {
                return $"{Ldap.Name(member)} was removed from {name} since.";
            }
        }

        foreach (var member in undo.Add ?? [])
        {
            if (await IsMember(ad, group, member))
            {
                return $"{Ldap.Name(member)} was added to {name} again since.";
            }
        }

        return null;
    }

    // gives back where the object is now, undoing a move changes its DN
    private static async Task<string> UndoStep(AdSession ad, string dn, StepUndo undo)
    {
        switch (undo.Kind)
        {
            case "set":
                if (undo.Was is { Count: > 0 } before)
                {
                    await Modify(ad, dn, new LdapMod(LdapChange.Replace, undo.Attribute!, [.. before]));
                }
                else if (undo.Now is { Count: > 0 })
                {
                    await Modify(ad, dn, new LdapMod(LdapChange.Delete, undo.Attribute!));
                }

                return dn;
            case "bit":
                // read again, an earlier step may have changed another bit
                var flags = (await ad.Read(dn, "userAccountControl"))?.Number("userAccountControl") ?? NormalAccount;
                await Modify(ad, dn, SetAccountFlags(undo.On ? flags | (long) undo.Bit : flags & ~(long) undo.Bit));
                return dn;
            case AccountOptions.MustChange:
                await Modify(ad, dn, PasswordLastSet(undo.On));
                return dn;
            case AccountOptions.CannotChange:
                await WriteCannotChange(ad, dn, Ldap.Name(dn), undo.On);
                return dn;
            case "groups":
            case "members":
                await UndoMembers(ad, dn, undo);
                return dn;
            case "place":
                await MoveTo(ad, dn, undo.Rdn!, undo.Parent!);
                return $"{undo.Rdn},{undo.Parent}";
            default:
                throw new ToolProblem(CannotUndo);
        }
    }

    private static async Task UndoMembers(AdSession ad, string dn, StepUndo undo)
    {
        var problems = new List<string>();

        async Task Change(LdapChange change, List<string>? others)
        {
            foreach (var other in others ?? [])
            {
                var group = undo.Kind == "groups" ? other : dn;
                var member = undo.Kind == "groups" ? dn : other;
                if ((await SetMember(ad, group, member, change)).Refused is { } refused)
                {
                    problems.Add(DescribeRefusal(refused, $"{ad.Account} {NoGroupRights} {Ldap.Name(group)}", other));
                }
            }
        }

        await Change(LdapChange.Add, undo.Add);
        await Change(LdapChange.Delete, undo.Remove);
        if (problems.Count > 0)
        {
            throw new ToolProblem($"Could not undo the whole change: {string.Join("; ", problems)}.");
        }
    }

    private static async Task<string> UndoDelete(AdSession ad, Change change)
    {
        var deleted = change.Object;
        if (!Guid.TryParse(deleted.Guid, out var id))
        {
            throw new ToolProblem($"{deleted.Name} cannot be found in the Recycle Bin.", StatusCodes.Status404NotFound);
        }

        var filter = $"(&(isDeleted=TRUE)(!(isRecycled=TRUE)){GuidFilter(id)})";
        var rows = await ad.Connection.FindDeleted($"CN=Deleted Objects,{ad.BaseDn}", filter, true, RestoreAttributes, 1, ad.Stop);
        if (rows.Count == 0)
        {
            var isBack = await ad.FindFirst(GuidFilter(id), "cn") is not null;
            throw new ToolProblem(
                isBack ? $"{deleted.Name} was already restored from the Recycle Bin." : $"{deleted.Name} is no longer in the Recycle Bin.",
                StatusCodes.Status409Conflict);
        }

        var dn = await RestoreRow(ad, rows[0]);
        Note(deleted with { Dn = dn }, new ChangeStep("Location", ["Recycle Bin"], [ad.PlaceName(Ldap.Parent(dn))]));
        return $"{deleted.Name} was restored from the Recycle Bin.";
    }

    private static ChangeStep? FindRename(Change change) =>
        change.Steps.FirstOrDefault(step => step.Undo?.Kind == "place" && step.Label == "Name");

    // the toast after an undo
    private static string DescribeUndo(Change change)
    {
        var name = change.Object.Name;
        if (FindRename(change) is { } rename)
        {
            return $"{name} was renamed back to {rename.Before.FirstOrDefault()}.";
        }

        if (change.Steps.Count != 1)
        {
            return $"{change.Steps.Count} attributes of {name} were set back.";
        }

        var step = change.Steps[0];
        var undo = step.Undo!;
        switch (undo.Kind)
        {
            case "groups":
                return DescribeGroupsUndo(name, undo);
            case "members":
                return DescribeMembersUndo(name, undo);
            case "place":
                return $"{name} was moved back to {step.Before.FirstOrDefault()}.";
            case "bit" when undo.Bit == Disabled:
                return $"{name} was {(undo.On ? "disabled" : "enabled")} again.";
            case "bit" or AccountOptions.MustChange or AccountOptions.CannotChange:
                return $"{name}'s {step.Label} option was set back to {step.Before.FirstOrDefault()}.";
            default:
                return step.Before.Count == 0
                    ? $"{name}'s {step.Label} was cleared."
                    : $"{name}'s {step.Label} was set back to {string.Join(", ", step.Before)}.";
        }
    }

    private static string DescribeGroupsUndo(string name, StepUndo undo)
    {
        var parts = new List<string>();
        if (undo.Add is { Count: > 0 } added)
        {
            parts.Add($"added back to {ShortList(added, "groups")}");
        }

        if (undo.Remove is { Count: > 0 } removed)
        {
            parts.Add($"removed from {ShortList(removed, "groups")} again");
        }

        return $"{name} was {string.Join(" and ", parts)}.";
    }

    private static string DescribeMembersUndo(string name, StepUndo undo)
    {
        static string Were(List<string> dns) => dns.Count == 1 ? "was" : "were";

        var parts = new List<string>();
        if (undo.Add is { Count: > 0 } added)
        {
            parts.Add($"{ShortList(added, "members")} {Were(added)} added back to {name}.");
        }

        if (undo.Remove is { Count: > 0 } removed)
        {
            parts.Add($"{ShortList(removed, "members")} {Were(removed)} removed from {name} again.");
        }

        return string.Join(" ", parts);
    }

    private static string ShortList(List<string> dns, string noun)
    {
        var names = dns.Select(Ldap.Name).ToList();
        return names.Count <= 3
            ? string.Join(", ", names)
            : $"{string.Join(", ", names.Take(2))} and {names.Count - 2} other {noun}";
    }
}
