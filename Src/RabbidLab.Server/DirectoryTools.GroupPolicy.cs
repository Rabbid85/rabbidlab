namespace RabbidLab.Server;

/// <summary>reading Group Policy: the lists come from AD, settings and reports from GPMC</summary>
public sealed partial class DirectoryTools : IGroupPolicy
{
    private static readonly string[] GpoAttributes =
    [
        "cn",
        "displayName",
        "flags",
        "versionNumber",
        "gPCWQLFilter",
        "whenCreated",
        "whenChanged",
        "gPCMachineExtensionNames",
        "gPCUserExtensionNames",
    ];

    private static readonly string[] PlaceAttributes = ["gPLink", "gPOptions"];

    // by GPO ID. Version is what it was read at, a GPO that changed is read again
    private readonly Dictionary<string, (string Version, GpoDetail Detail)> gpoDetails = [];

    /// <summary>swapped out in the tests</summary>
    public IGpmc Gpmc { get; set; } = OperatingSystem.IsWindows() ? new WindowsGpmc() : new NoGpmc();

    public async Task<GroupPolicyView> GroupPolicy(CancellationToken stop)
    {
        var setup = GetSetup();
        using var ldap = await Open(stop);
        return new GroupPolicyView(
            setup.Domain!,
            setup.Account!,
            Gpmc.Here,
            await ReadGpos(ldap, stop),
            await ReadGpoPlaces(ldap, setup.Domain!, stop),
            await ReadWmiFilters(ldap, stop),
            ReadBackups());
    }

    public async Task<GpoDetail> GpoDetail(string id, CancellationToken stop)
    {
        var gpo = await FindGpo(id, stop);
        var version = $"{gpo.ComputerVersion}.{gpo.UserVersion}.{gpo.Changed?.Ticks}";
        lock (gpoDetails)
        {
            if (gpoDetails.TryGetValue(gpo.Id, out var known) && known.Version == version)
            {
                return known.Detail;
            }
        }

        var xml = await ReadReport(gpo, isHtml: false, stop);
        var detail = GpoReports.Parse(gpo.Id, xml);
        lock (gpoDetails)
        {
            gpoDetails[gpo.Id] = (version, detail);
        }

        return detail;
    }

    public async Task<(string Html, string Name)> GpoReport(string id, CancellationToken stop)
    {
        var gpo = await FindGpo(id, stop);
        return (await ReadReport(gpo, isHtml: true, stop), gpo.Name);
    }

    public async Task<string> GpoName(string id, CancellationToken stop)
    {
        try
        {
            return (await FindGpo(id, stop)).Name;
        }
        catch (ToolProblem)
        {
            return id;
        }
    }

    public string PlaceName(string dn)
    {
        var domain = GetSetup().Domain!;
        return GpoPlacePath(dn, BaseDnOf(domain), domain);
    }

    private Task<string> ReadReport(GpoView gpo, bool isHtml, CancellationToken stop) =>
        RunGpmc(GpoLogin.None, target => Gpmc.Report(target, gpo.Id, isHtml), stop, readsOnly: true);

    // delegation can change without the GPO getting a new version
    private void ForgetGpoDetail(string id)
    {
        lock (gpoDetails)
        {
            gpoDetails.Remove(id);
        }
    }

    private static string Policies(string baseDn) => $"CN=Policies,CN=System,{baseDn}";

    private static async Task<List<GpoView>> ReadGpos(ILdap ldap, CancellationToken stop)
    {
        var rows = await ldap.Find(
            Policies(ldap.BaseDn),
            "(objectClass=groupPolicyContainer)",
            true,
            GpoAttributes,
            Ldap.WholeDomain,
            stop);
        return [.. rows
            .Select(ToGpo)
            .OfType<GpoView>()
            .OrderBy(gpo => gpo.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static async Task<List<GpoPlaceView>> ReadGpoPlaces(ILdap ldap, string domain, CancellationToken stop)
    {
        var baseDn = ldap.BaseDn;
        var ous = await ldap.Find(
            baseDn,
            "(objectClass=organizationalUnit)",
            true,
            PlaceAttributes,
            Ldap.WholeDomain,
            stop);
        var places = ous
            .Select(row => ToGpoPlace(row, baseDn, domain))
            .OrderBy(place => place.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (await ldap.Read(baseDn, PlaceAttributes, stop) is { } root)
        {
            places.Insert(0, ToGpoPlace(root, baseDn, domain));
        }

        return places;
    }

    // null when the folder isn't named after a GPO
    private static GpoView? ToGpo(LdapRow row)
    {
        if (row.Text("cn") is not { } cn || GpoLinks.FindGuid(cn) is null)
        {
            return null;
        }

        // user version in the high half, computer version in the low one
        var version = row.Number("versionNumber") ?? 0;
        return new GpoView(
            Id: cn.ToUpperInvariant(),
            Name: row.Text("displayName") ?? cn,
            Status: (int) ((row.Number("flags") ?? 0) & 3),
            ComputerVersion: (int) (version & 0xFFFF),
            UserVersion: (int) ((version >> 16) & 0xFFFF),
            Wmi: GpoLinks.FindGuid(row.Text("gPCWQLFilter")),
            Created: ReadTime(row.Text("whenCreated")),
            Changed: ReadTime(row.Text("whenChanged")),
            HasComputer: !string.IsNullOrWhiteSpace(row.Text("gPCMachineExtensionNames")),
            HasUser: !string.IsNullOrWhiteSpace(row.Text("gPCUserExtensionNames")));
    }

    private static GpoPlaceView ToGpoPlace(LdapRow row, string baseDn, string domain)
    {
        var isDomain = IsSameDn(row.Dn, baseDn);
        var links = new List<GpoLinkView>();
        var order = 0;
        foreach (var link in GpoLinks.Parse(row.Text("gPLink")))
        {
            order++;
            if (link.Gpo is not null)
            {
                var isEnforced = (link.Flags & GpoLinks.Enforced) != 0;
                links.Add(new GpoLinkView(link.Gpo, order, !IsOff(link), isEnforced));
            }
        }

        return new GpoPlaceView(
            Dn: row.Dn,
            Name: isDomain ? domain : Ldap.Name(row.Dn),
            Path: GpoPlacePath(row.Dn, baseDn, domain),
            Domain: isDomain,
            Blocked: ((row.Number("gPOptions") ?? 0) & 1) != 0,
            Links: links);
    }

    private static string GpoPlacePath(string dn, string baseDn, string domain)
    {
        var path = Ldap.Path(dn, baseDn).Replace(" / ", "/", StringComparison.Ordinal);
        return path.Length == 0 ? domain : $"{domain}/{path}";
    }

    private static bool IsSameDn(string dn, string? other) => string.Equals(dn, other, StringComparison.OrdinalIgnoreCase);

    private async Task<GpoView> FindGpo(string id, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        return ToGpo(await FindGpoRow(ldap, id, stop)) ?? throw NoSuchGpo();
    }

    private static async Task<LdapRow> FindGpoRow(ILdap ldap, string id, CancellationToken stop) =>
        await ldap.Read($"CN={ReadGpoId(id)},{Policies(ldap.BaseDn)}", GpoAttributes, stop) ?? throw NoSuchGpo();

    private static ToolProblem NoSuchGpo() =>
        new("The GPO no longer exists in the domain.", StatusCodes.Status404NotFound);

    private static string ReadGpoId(string id) =>
        GpoLinks.FindGuid(id) is { } guid && guid.Length == id.Trim().Length
            ? guid
            : throw new ToolProblem("That is not a valid GPO ID.");
}
