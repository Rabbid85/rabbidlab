namespace RabbidLab.Server;

/// <summary>Group Policy changes that are only attributes in AD</summary>
public sealed partial class DirectoryTools
{
    private const int LongestGpoName = 200;

    public Task RenameGpo(string id, string name, GpoLogin login, CancellationToken stop) =>
        Change(
            login,
            async (ldap, _) =>
            {
                var newName = ReadGpoName(name);
                var gpo = await FindGpoRow(ldap, id, stop);
                await RefuseTakenGpoName(ldap, newName, gpo.Dn, stop);
                await ldap.Modify(gpo.Dn, [new(LdapChange.Replace, "displayName", newName)], stop);
            },
            stop);

    public Task SetGpoStatus(string id, bool computer, bool user, GpoLogin login, CancellationToken stop) =>
        Change(
            login,
            async (ldap, _) =>
            {
                var gpo = await FindGpoRow(ldap, id, stop);
                var flags = (user ? 0 : 1) | (computer ? 0 : 2);
                await ldap.Modify(gpo.Dn, [new(LdapChange.Replace, "flags", ToText(flags))], stop);
            },
            stop);

    public Task Link(string gpo, string target, GpoLinkChange change, GpoLogin login, CancellationToken stop) =>
        Change(
            login,
            async (ldap, _) =>
            {
                var id = ReadGpoId(gpo);
                if (change.Add)
                {
                    await FindGpoRow(ldap, id, stop);
                }

                var place = await FindGpoPlace(ldap, target, stop);
                var links = GpoLinks.Parse(place.Text("gPLink"));
                if (change.Add)
                {
                    AddLink(links, id, ldap.BaseDn, change.Enforced == true);
                }
                else
                {
                    ChangeLink(links, id, change);
                }

                await ldap.Modify(place.Dn, [new(LdapChange.Replace, "gPLink", GpoLinks.Build(links))], stop);
            },
            stop);

    public Task SetBlocked(string target, bool blocked, GpoLogin login, CancellationToken stop) =>
        Change(
            login,
            async (ldap, _) =>
            {
                var place = await FindGpoPlace(ldap, target, stop);
                if (PlainText.IsSame(place.Dn, ldap.BaseDn))
                {
                    throw new ToolProblem("Inheritance cannot be blocked at the domain level.");
                }

                await ldap.Modify(place.Dn, [new(LdapChange.Replace, "gPOptions", blocked ? "1" : "0")], stop);
            },
            stop);

    private static bool IsLinkOf(GpoLinks.Entry link, string gpo) =>
        string.Equals(link.Gpo, gpo, StringComparison.OrdinalIgnoreCase);

    // last like GPMC does it, so the ones already there still win
    private static void AddLink(List<GpoLinks.Entry> links, string gpo, string baseDn, bool isEnforced)
    {
        if (links.Exists(link => IsLinkOf(link, gpo)))
        {
            throw new ToolProblem("The GPO is already linked to that location.");
        }

        links.Add(new GpoLinks.Entry(GpoLinks.PathOf(gpo, baseDn), gpo, isEnforced ? GpoLinks.Enforced : 0));
    }

    private static void ChangeLink(List<GpoLinks.Entry> links, string gpo, GpoLinkChange change)
    {
        var index = links.FindIndex(link => IsLinkOf(link, gpo));
        if (index < 0)
        {
            throw new ToolProblem("The GPO is no longer linked to that location.");
        }

        var link = links[index];
        links.RemoveAt(index);
        if (change.Remove)
        {
            return;
        }

        var flags = link.Flags;
        if (change.Enabled is { } isEnabled)
        {
            flags = isEnabled ? flags & ~GpoLinks.Disabled : flags | GpoLinks.Disabled;
        }

        if (change.Enforced is { } isEnforced)
        {
            flags = isEnforced ? flags | GpoLinks.Enforced : flags & ~GpoLinks.Enforced;
        }

        var place = Math.Clamp((change.Order ?? index + 1) - 1, 0, links.Count);
        links.Insert(place, link with { Flags = flags });
    }

    // the domain itself or an OU in it
    private static async Task<LdapRow> FindGpoPlace(ILdap ldap, string? typed, CancellationToken stop)
    {
        var dn = PlainText.Trimmed(typed) ?? throw new ToolProblem("Select where to link the GPO.");
        if (!dn.EndsWith(ldap.BaseDn, StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolProblem("That location is not in this domain.");
        }

        const string Filter = "(|(objectClass=organizationalUnit)(objectClass=domainDNS))";
        var rows = await ldap.Find(dn, Filter, false, PlaceAttributes, 1, stop);
        return rows.FirstOrDefault() ?? throw new ToolProblem("The OU no longer exists.", StatusCodes.Status404NotFound);
    }

    private static string ReadGpoName(string? typed)
    {
        var name = PlainText.Trimmed(typed) ?? throw new ToolProblem("Enter a name for the GPO.");
        return name.Length <= LongestGpoName ? name : throw new ToolProblem("The name is too long. Use 200 characters or fewer.");
    }

    // AD would take two with the same name. except is the one being renamed
    private static async Task RefuseTakenGpoName(ILdap ldap, string name, string? except, CancellationToken stop)
    {
        var filter = $"(&(objectClass=groupPolicyContainer)(displayName={Ldap.EscapeFilter(name)}))";
        var sameName = await ldap.Find(Policies(ldap.BaseDn), filter, true, ["cn"], 2, stop);
        if (sameName.Any(row => !PlainText.IsSame(row.Dn, except)))
        {
            throw new ToolProblem($"A GPO named {name} already exists.");
        }
    }
}
