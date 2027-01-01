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

    public async Task<AdOu> CreateOu(NewAdOu form, CancellationToken stop)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > 64 || name.Any(char.IsControl))
        {
            throw new ToolProblem("OU names must be 1 to 64 characters.");
        }

        using var ad = await OpenSession(stop);
        var parent = await FindPlaceForNew(ad, form.In, ad.Scope);
        CheckMayCreateIn(ad, parent, "OUs");
        CheckReach(parent);
        if (parent.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolProblem($"{ad.PathOf(parent)} is a container. An OU can only be created in the domain or in another OU.");
        }

        var dn = $"OU={Ldap.Escape(name)},{parent}";
        await AddOu(ad, dn);

        var row = await ad.Read(dn, "ou", "objectGUID") ?? throw new ToolProblem($"{name} was created, but could not be read back.");
        NoteNoUndo(
            ToChanged(row, "ou"),
            "Undoing a create would delete the OU. Delete it in Active Directory Users and Computers instead.",
            new ChangeStep("OU", ["None"], [$"{name} in {ad.PlaceName(parent)}"]));
        return new AdOu(row.Dn, name, ad.PathOf(row.Dn));
    }

    private static async Task AddOu(AdSession ad, string dn)
    {
        try
        {
            await ad.Connection.Add(dn, new Dictionary<string, object[]> { ["objectClass"] = ["organizationalUnit"] }, ad.Stop);
        }
        catch (LdapRefused e)
        {
            var place = ad.PlaceName(Ldap.Parent(dn));
            throw new ToolProblem(e.Code switch
            {
                LdapRefused.EntryExists => $"An object named {Ldap.Name(dn)} already exists in {place}.",
                LdapRefused.InsufficientRights => $"Access denied. {ad.Account} does not have permission to create OUs in {place}.",
                _ => Explain(e, ad.Account),
            });
        }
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
