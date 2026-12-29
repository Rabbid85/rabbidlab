namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    public async Task SetNewPlace(string kind, string dn, CancellationToken stop)
    {
        var setup = GetSetup();
        if (kind == "leavers" && PlainText.Trimmed(dn) is null)
        {
            SaveDefault(setup, x => x.LeaverOu = null);
            return;
        }

        using var ad = await OpenSession(stop);
        var fallback = kind switch
        {
            "groups" => NewGroupsPlace(setup),
            "computers" => NewComputersPlace(setup),
            _ => NewUsersPlace(setup),
        };
        var place = await FindPlaceForNew(ad, dn, fallback);
        if (kind == "leavers" && !Ldap.Under(place, ad.Scope))
        {
            throw new ToolProblem($"The service account can only move users within {ad.ScopeName(ad.Scope)}.");
        }

        CheckMayCreateIn(ad, place, kind);
        SaveDefault(setup, x =>
        {
            switch (kind)
            {
                case "users":
                    x.NewUsers = place;
                    break;
                case "groups":
                    x.NewGroups = place;
                    break;
                case "computers":
                    x.NewComputers = place;
                    break;
                case "leavers":
                    x.LeaverOu = place;
                    break;
            }
        });
    }

    public async Task SetNewUserGroups(IReadOnlyList<string> groups, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var before = ad.Setup.NewUserGroups ?? [];
        var after = new List<string>();
        foreach (var group in CleanNames(groups))
        {
            // only new ones are checked, or one deleted group would block every change here
            var isKept = before.Contains(group, StringComparer.OrdinalIgnoreCase);
            after.Add(isKept ? group : (await FindChangeableGroup(ad, group)).Dn);
        }

        SaveDefault(ad.Setup, x => x.NewUserGroups = after.Count > 0 ? after : null);
    }

    public void SetArchiveShare(string share)
    {
        var path = PlainText.Trimmed(share)?.TrimEnd('\\');
        if (path is not null)
        {
            HomeFolders.Check(path, isShareFine: true);
        }

        SaveDefault(GetSetup(), x => x.ArchiveShare = path);
    }

    public async Task<List<AdOu>> Places(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var places = new List<AdOu>();
        foreach (var root in RootsUnder(ad.Scope))
        {
            places.AddRange(await ReadPlaces(ad.Connection, root, stop));
        }

        return places;
    }

    private void SaveDefault(DirectoryToolsFile before, Action<DirectoryToolsFile> change)
    {
        lock (file.Gate)
        {
            // someone may have disconnected it meanwhile, don't bring it back
            var now = Load();
            if (now.Account != before.Account || now.Domain != before.Domain || now.Scope != before.Scope)
            {
                throw new ToolProblem("The service account was changed while saving. Try again.", StatusCodes.Status409Conflict);
            }

            Save(now.With(change), keepConnections: true);
        }
    }

    // same list ADUC shows, without the ones it hides until Advanced Features is on
    private static async Task<List<AdOu>> ReadPlaces(ILdap ldap, string root, CancellationToken stop)
    {
        const string Filter = "(&(|(objectClass=organizationalUnit)(objectClass=container)(objectClass=builtinDomain))(!(showInAdvancedViewOnly=TRUE)))";
        var system = $",CN=System,{ldap.BaseDn}";
        var rows = await ldap.Find(root, Filter, true, ["ou", "cn", "objectClass"], Ldap.WholeDomain, stop);
        return
        [
            .. rows
                .Where(row => !row.Dn.EndsWith(system, StringComparison.OrdinalIgnoreCase))
                .Select(row => new AdOu(
                    row.Dn,
                    row.Text("ou") ?? row.Text("cn") ?? Ldap.Name(row.Dn),
                    Ldap.Path(row.Dn, ldap.BaseDn),
                    WhyFixed(row, ldap.BaseDn)))
                .OrderBy(place => place.Path, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static string? WhyFixed(LdapRow row, string baseDn)
    {
        if (row.Texts("objectClass").Contains("builtinDomain", StringComparer.OrdinalIgnoreCase))
        {
            return "Contains the default built-in groups. New objects cannot be created here.";
        }

        if (row.Dn.Equals($"CN=ForeignSecurityPrincipals,{baseDn}", StringComparison.OrdinalIgnoreCase))
        {
            return "Holds security principals from trusted domains. New objects cannot be created here.";
        }

        return row.Dn.Equals($"OU=Domain Controllers,{baseDn}", StringComparison.OrdinalIgnoreCase)
            ? "Reserved for domain controllers."
            : null;
    }

    private static async Task<string> FindPlace(AdSession ad, string? dn, string fallback)
    {
        var wanted = PlainText.Trimmed(dn) ?? fallback;
        if (!Ldap.Under(wanted, ad.BaseDn))
        {
            throw new ToolProblem("That location is not in this domain.");
        }

        return (await ad.Read(wanted, "distinguishedName"))?.Dn
            ?? throw new ToolProblem($"{ad.PathOf(wanted)} no longer exists in Active Directory.");
    }

    private static async Task<string> FindPlaceForNew(AdSession ad, string? dn, string fallback)
    {
        var place = await FindPlace(ad, dn, fallback);
        var row = await ad.Read(place, "objectClass");
        return row is not null && WhyFixed(row, ad.BaseDn) is { } problem ? throw new ToolProblem(problem) : place;
    }

    private static void CheckMayCreateIn(AdSession ad, string place, string kind)
    {
        if (!Ldap.Under(place, ad.Scope))
        {
            throw new ToolProblem($"The service account can only create {kind} in {ad.ScopeName(ad.Scope)}.");
        }
    }

    // Users and Computers are where AD puts things itself, but only when we have the whole domain
    private static string NewUsersPlace(DirectoryToolsFile setup) =>
        setup.NewUsers ?? (IsWholeDomain(setup) ? $"CN=Users,{setup.Scope}" : setup.Scope!);

    private static string NewGroupsPlace(DirectoryToolsFile setup) => setup.NewGroups ?? NewUsersPlace(setup);

    private static string NewComputersPlace(DirectoryToolsFile setup) =>
        setup.NewComputers ?? (IsWholeDomain(setup) ? $"CN=Computers,{setup.Scope}" : setup.Scope!);

    private static bool IsWholeDomain(DirectoryToolsFile setup) =>
        string.Equals(setup.Scope, BaseDnOf(setup.Domain!), StringComparison.OrdinalIgnoreCase);
}
