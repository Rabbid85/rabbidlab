using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private const int AccountsListed = 50;
    private const int AnythingListed = 60;

    public async Task<List<AdMember>> FindAnything(string? search, CancellationToken stop)
    {
        var match = MatchFilter(search, "cn", "ou", "sAMAccountName", "displayName", "name");
        if (match.Length == 0)
        {
            return [];
        }

        using var ad = await OpenSession(stop);
        var rows = await ad.Connection.Find(
            ad.BaseDn,
            $"(&(|(objectClass=user)(objectClass=group)(objectClass=organizationalUnit)(objectClass=container)){match})",
            true,
            ["objectClass", "cn", "ou", "name", "sAMAccountName", "displayName"],
            AnythingListed,
            stop);
        return [.. rows.Select(row => ToFound(ad, row)).OrderBy(found => found.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static AdMember ToFound(AdSession ad, LdapRow row)
    {
        var kind = KindOf(row);
        var username = row.Text("sAMAccountName");
        var name = (kind == "user" ? row.Text("displayName") : null)
            ?? row.Text("cn")
            ?? row.Text("ou")
            ?? row.Text("name")
            ?? Ldap.Name(row.Dn);
        return new AdMember(
            row.Dn,
            name,
            kind,
            kind == "computer" ? username?.TrimEnd('$') : username,
            ad.PathOf(Ldap.Parent(row.Dn)));
    }

    public async Task<AdPlace> Browse(string? dn, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var top = CheckPlace(ad.Connection, dn);
        CheckReach(top);
        return await ReadPlace(ad.Connection, top, ad.Domain, stop);
    }

    public async Task<AdPlace> BrowseAs(
        string? domain,
        string username,
        string password,
        string? dn,
        CancellationToken stop)
    {
        var picked = PickDomain(domain);
        using var ldap = await SignInAs(picked, username, password, stop);
        return await ReadPlace(ldap, CheckPlace(ldap, dn), picked, stop);
    }

    private static string CheckPlace(ILdap ldap, string? dn) =>
        string.IsNullOrWhiteSpace(dn) ? ldap.BaseDn : CheckDomain(dn, ldap.BaseDn);

    private static async Task<AdPlace> ReadPlace(ILdap ldap, string dn, string domain, CancellationToken stop)
    {
        var isTop = string.Equals(dn, ldap.BaseDn, StringComparison.OrdinalIgnoreCase);
        var rows = await ldap.FindChildren(dn, ["objectClass", "name", "description", "displayName"], Limit, stop);
        var items = rows
            .Select(ToPlaceItem)
            .OrderBy(item => OrderOf(item.Kind))
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase);
        return new AdPlace(
            dn,
            isTop ? domain : Ldap.Name(dn),
            Ldap.Path(dn, ldap.BaseDn),
            isTop ? null : Ldap.Parent(dn),
            [.. items],
            rows.Count >= Limit);
    }

    private static AdPlaceItem ToPlaceItem(LdapRow row)
    {
        var kind = KindOf(row);
        return new AdPlaceItem(
            row.Dn,
            row.Text("displayName") ?? row.Text("name") ?? Ldap.Name(row.Dn),
            kind,
            kind is "ou" or "container" or "other",
            row.Text("description"));
    }

    // folders on top
    private static int OrderOf(string kind) => kind switch
    {
        "ou" or "container" => 0,
        "other" => 1,
        _ => 2,
    };

    public async Task<List<AdAccountHit>> LookAccounts(
        string? domain,
        string? search,
        string? place,
        CancellationToken stop)
    {
        var picked = PickDomain(domain);
        using var ldap = await OpenAsComputer(picked, stop);
        try
        {
            var rows = !string.IsNullOrWhiteSpace(place) && string.IsNullOrWhiteSpace(search)
                ? await FindAccountsIn(ldap, CheckDomain(place, ldap.BaseDn), stop)
                : await FindAccounts(ldap, search?.Trim() ?? "", stop);
            return
            [
                .. rows
                    .Where(row => row.Text("sAMAccountName") is { Length: > 0 } username && !IsSystemAccount(row, username))
                    .Select(row => ToHit(ldap, row))
                    .OrderBy(hit => hit.Username, StringComparer.OrdinalIgnoreCase),
            ];
        }
        catch (LdapRefused)
        {
            throw new ToolProblem(CannotLook(picked));
        }
    }

    private static readonly string[] AccountAttributes =
    [
        "objectClass",
        "sAMAccountName",
        "displayName",
        "description",
        "userAccountControl",
        "isCriticalSystemObject",
    ];

    private static async Task<List<LdapRow>> FindAccountsIn(ILdap ldap, string ou, CancellationToken stop)
    {
        var rows = await ldap.FindChildren(ou, AccountAttributes, Limit, stop);
        return [.. rows.Where(row => KindOf(row) == "user")];
    }

    private static async Task<List<LdapRow>> FindAccounts(ILdap ldap, string search, CancellationToken stop)
    {
        // nothing typed yet, so guess by name
        var match = search.Length == 0
            ? "(|(sAMAccountName=svc*)(description=*service*))"
            : MatchFilter(search, "sAMAccountName", "displayName", "cn");

        // Exchange makes a pile of $, SM_ and HealthMailbox accounts nobody should pick
        var filter = "(&(objectCategory=person)(objectClass=user)(!(isCriticalSystemObject=TRUE))"
            + $"(!(sAMAccountName=$*))(!(sAMAccountName=SM_*))(!(sAMAccountName=HealthMailbox*)){match})";
        return await ldap.Find(ldap.BaseDn, filter, true, AccountAttributes, AccountsListed, stop);
    }

    private static AdAccountHit ToHit(ILdap ldap, LdapRow row) =>
        new(
            row.Text("sAMAccountName")!,
            row.Text("displayName"),
            row.Text("description"),
            Ldap.Path(Ldap.Parent(row.Dn), ldap.BaseDn),
            ((row.Number("userAccountControl") ?? 0) & Disabled) == 0);

    public async Task<List<AdOu>> LookPlaces(string? domain, CancellationToken stop)
    {
        var picked = PickDomain(domain);
        using var ldap = await OpenAsComputer(picked, stop);
        try
        {
            return await ReadPlaces(ldap, ldap.BaseDn, stop);
        }
        catch (LdapRefused)
        {
            throw new ToolProblem(CannotLook(picked));
        }
    }

    private async Task<ILdap> OpenAsComputer(string domain, CancellationToken stop) =>
        await Ldap.OpenAnonymous(domain, await FindHost(domain, stop), stop) ?? throw new ToolProblem(CannotLook(domain));

    private static string CannotLook(string domain) =>
        $"This server cannot read {domain} with its computer account. Enter the account name instead.";
}
