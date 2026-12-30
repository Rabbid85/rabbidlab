using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>WMI filters, objects of their own in AD that a GPO points at</summary>
public sealed partial class DirectoryTools
{
    private const int LongestWmiQuery = 4000;

    private static readonly string[] WmiFilterAttributes =
    [
        "msWMI-ID",
        "msWMI-Name",
        "msWMI-Parm1",
        "msWMI-Parm2",
        "msWMI-Author",
        "msWMI-ChangeDate",
    ];

    private sealed record WmiFilterText(string Name, string? Description, string Parm2);

    public Task<string?> SetGpoWmi(string id, string? filter, GpoLogin login, CancellationToken stop) =>
        Change<string?>(
            login,
            async (ldap, setup) =>
            {
                var gpo = await FindGpoRow(ldap, id, stop);
                if (string.IsNullOrWhiteSpace(filter))
                {
                    if (gpo.Text("gPCWQLFilter") is not null)
                    {
                        await ldap.Modify(gpo.Dn, [new(LdapChange.Delete, "gPCWQLFilter")], stop);
                    }
                    return null;
                }

                var filterId = ReadGpoId(filter);
                var found = await FindWmiFilter(ldap, filterId, stop)
                    ?? throw new ToolProblem("The WMI filter no longer exists in the domain.");
                await ldap.Modify(gpo.Dn, [new(LdapChange.Replace, "gPCWQLFilter", $"[{setup.Domain};{filterId};0]")], stop);
                return found.Text("msWMI-Name") ?? filterId;
            },
            stop);

    public Task<string> SaveWmiFilter(WmiFilterEdit edit, GpoLogin login, string by, CancellationToken stop) =>
        Change(
            login,
            (ldap, _) =>
            {
                var text = ReadWmiFilter(edit);
                return string.IsNullOrWhiteSpace(edit.Id)
                    ? AddWmiFilter(ldap, text, by, stop)
                    : EditWmiFilter(ldap, ReadGpoId(edit.Id), text, stop);
            },
            stop);

    public Task DeleteWmiFilter(string id, GpoLogin login, CancellationToken stop) =>
        Change(
            login,
            async (ldap, _) =>
            {
                var filterId = ReadGpoId(id);
                var filter = await FindWmiFilter(ldap, filterId, stop) ?? throw NoSuchWmiFilter();
                await RefuseUsedWmiFilter(ldap, filterId, stop);
                await ldap.Delete(filter.Dn, stop);
            },
            stop);

    private static string WmiFilters(string baseDn) => $"CN=SOM,CN=WMIPolicy,CN=System,{baseDn}";

    private static async Task<List<WmiFilterView>> ReadWmiFilters(ILdap ldap, CancellationToken stop)
    {
        var rows = await ldap.Find(
            WmiFilters(ldap.BaseDn),
            "(objectClass=msWMI-Som)",
            true,
            WmiFilterAttributes,
            Limit,
            stop);
        return [.. rows
            .Select(ToWmiFilter)
            .OfType<WmiFilterView>()
            .OrderBy(filter => filter.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static WmiFilterView? ToWmiFilter(LdapRow row)
    {
        if (row.Text("msWMI-ID") is not { } id)
        {
            return null;
        }

        var queries = WmiQueries.Parse(row.Text("msWMI-Parm2"));
        var (space, query) = queries.Count > 0 ? queries[0] : (WmiQueries.DefaultSpace, "");
        return new WmiFilterView(
            Id: id.ToUpperInvariant(),
            Name: row.Text("msWMI-Name") ?? id,
            Description: PlainText.Trimmed(row.Text("msWMI-Parm1")),
            Space: space,
            Query: query,
            Queries: queries.Count,
            Author: PlainText.Trimmed(row.Text("msWMI-Author")),
            Changed: WmiQueries.Date(row.Text("msWMI-ChangeDate")));
    }

    private static async Task<LdapRow?> FindWmiFilter(ILdap ldap, string id, CancellationToken stop)
    {
        var filter = $"(&(objectClass=msWMI-Som)(msWMI-ID={Ldap.EscapeFilter(id)}))";
        var rows = await ldap.Find(WmiFilters(ldap.BaseDn), filter, true, WmiFilterAttributes, 1, stop);
        return rows.FirstOrDefault();
    }

    private static ToolProblem NoSuchWmiFilter() =>
        new("The WMI filter no longer exists in the domain.", StatusCodes.Status404NotFound);

    private static WmiFilterText ReadWmiFilter(WmiFilterEdit edit)
    {
        var name = PlainText.Trimmed(edit.Name) ?? throw new ToolProblem("Enter a name for the filter.");

        var query = Spaces().Replace(edit.Query ?? "", " ").Trim();
        var isSelect = query.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase);
        if (!isSelect || query.Length > LongestWmiQuery || query.Contains(';', StringComparison.Ordinal))
        {
            throw new ToolProblem("Enter a single WQL SELECT query, for example SELECT * FROM Win32_OperatingSystem WHERE ProductType = 1.");
        }

        var space = PlainText.Trimmed(edit.Space) ?? WmiQueries.DefaultSpace;
        if (!WmiNamespace().IsMatch(space))
        {
            throw new ToolProblem(@"Enter a namespace such as root\CIMv2.");
        }

        return new WmiFilterText(name, PlainText.Trimmed(edit.Description), WmiQueries.Build(space, query));
    }

    private static async Task<string> AddWmiFilter(ILdap ldap, WmiFilterText text, string by, CancellationToken stop)
    {
        await RefuseTakenWmiFilterName(ldap, text.Name, null, stop);

        var id = Guid.NewGuid().ToString("B").ToUpperInvariant();
        var now = WmiQueries.Date(DateTime.UtcNow);
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["msWMI-Som"],
            ["msWMI-ID"] = [id],
            ["msWMI-Name"] = [text.Name],
            ["msWMI-Parm2"] = [text.Parm2],
            ["msWMI-Author"] = [by],
            ["msWMI-ChangeDate"] = [now],
            ["msWMI-CreationDate"] = [now],
            ["showInAdvancedViewOnly"] = ["TRUE"],
        };
        if (text.Description is not null)
        {
            attributes["msWMI-Parm1"] = [text.Description];
        }

        await ldap.Add($"CN={id},{WmiFilters(ldap.BaseDn)}", attributes, stop);
        return id;
    }

    private static async Task<string> EditWmiFilter(ILdap ldap, string id, WmiFilterText text, CancellationToken stop)
    {
        var filter = await FindWmiFilter(ldap, id, stop) ?? throw NoSuchWmiFilter();
        await RefuseTakenWmiFilterName(ldap, text.Name, id, stop);

        List<LdapMod> changes =
        [
            new(LdapChange.Replace, "msWMI-Name", text.Name),
            new(LdapChange.Replace, "msWMI-Parm2", text.Parm2),
            new(LdapChange.Replace, "msWMI-ChangeDate", WmiQueries.Date(DateTime.UtcNow)),
        ];
        if (text.Description is not null)
        {
            changes.Add(new(LdapChange.Replace, "msWMI-Parm1", text.Description));
        }
        else if (filter.Text("msWMI-Parm1") is not null)
        {
            changes.Add(new(LdapChange.Delete, "msWMI-Parm1"));
        }

        await ldap.Modify(filter.Dn, changes, stop);
        return id;
    }

    // except is the filter being edited
    private static async Task RefuseTakenWmiFilterName(ILdap ldap, string name, string? except, CancellationToken stop)
    {
        var filter = $"(&(objectClass=msWMI-Som)(msWMI-Name={Ldap.EscapeFilter(name)}))";
        var sameName = await ldap.Find(WmiFilters(ldap.BaseDn), filter, true, ["msWMI-ID"], 2, stop);
        if (sameName.Any(row => !string.Equals(row.Text("msWMI-ID"), except, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ToolProblem($"A WMI filter named {name} already exists.");
        }
    }

    private static async Task RefuseUsedWmiFilter(ILdap ldap, string id, CancellationToken stop)
    {
        const int MostNamed = 50;
        var filter = $"(&(objectClass=groupPolicyContainer)(gPCWQLFilter=*{Ldap.EscapeFilter(id)}*))";
        var gpos = await ldap.Find(Policies(ldap.BaseDn), filter, true, ["displayName"], MostNamed, stop);
        if (gpos.Count == 0)
        {
            return;
        }

        var names = string.Join(", ", gpos.Select(gpo => gpo.Text("displayName")));
        throw new ToolProblem(gpos.Count == 1
            ? $"{names} uses this filter. Remove it from that GPO first."
            : $"{names} use this filter. Remove it from those GPOs first.");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^root(\\[A-Za-z0-9_]+)*$")]
    private static partial Regex WmiNamespace();
}
