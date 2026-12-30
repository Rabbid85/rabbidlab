using System.Globalization;
using System.Net.Sockets;
using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

/// <summary>what the sync signs in to each DC with</summary>
public sealed record SyncLogin(string User, string Password);

public sealed partial class DirectoryTools
{
    private const int MostChanges = 300;
    private const int MostDcs = 200;
    private const int ObjectsAtOnce = 40;
    private const int ReadOnlyDc = 0x04000000;

    private static readonly string[] SyncAttributes =
    [
        "objectGUID",
        "objectClass",
        "cn",
        "name",
        "displayName",
        "sAMAccountName",
        "whenCreated",
        "msDS-ReplAttributeMetaData",
        "msDS-ReplValueMetaData",
        "title",
        "department",
        "company",
        "manager",
        "telephoneNumber",
        "mobile",
        "mail",
        "physicalDeliveryOfficeName",
        "description",
        "userPrincipalName",
        "userAccountControl",
        "lockoutTime",
        "givenName",
        "sn",
        "info",
        "managedBy",
    ];

    /// <summary>every DC in the domain and its site, read-only ones last</summary>
    public async Task<(string Domain, List<SyncDc> Dcs)> SyncDcs(CancellationToken stop)
    {
        // 8192 is a DC, 67108864 a read-only one
        const string filter = "(&(objectCategory=computer)(|(userAccountControl:1.2.840.113556.1.4.803:=8192)(userAccountControl:1.2.840.113556.1.4.803:=67108864)))";
        string[] attributes = ["cn", "dNSHostName", "serverReferenceBL", "userAccountControl"];
        using var ldap = await Open(stop);
        var rows = await ldap.Find(ldap.BaseDn, filter, true, attributes, MostDcs, stop);
        var dcs = rows
            .Select(ToSyncDc)
            .Where(dc => dc.Host.Length > 0)
            .OrderBy(dc => dc.ReadOnly)
            .ThenBy(dc => dc.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (GetSetup().Domain!, dcs);
    }

    /// <summary>null while AD is read-only, that can't sync</summary>
    public SyncLogin? SyncLogin()
    {
        var setup = GetSetup();
        return !setup.ReadOnly && secrets.TryDecrypt(setup.Password) is { } password
            ? new SyncLogin($"{setup.Account}@{setup.Domain}", password)
            : null;
    }

    /// <summary>what changed since then and which DC has it, one that doesn't answer is in Unreadable</summary>
    public async Task<SyncScan> SyncScan(IReadOnlyList<SyncDc> dcs, DateTime since, CancellationToken stop)
    {
        var unreadable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var views = new List<DcView>();
        try
        {
            foreach (var dc in dcs)
            {
                await TryRead(dc, async () => views.Add(await ReadChanged(dc, since, stop)));
            }

            var newest = views
                .SelectMany(view => view.Objects)
                .GroupBy(found => found.Key, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(copies => copies.Max(copy => LastChange(copy.Value)))
                .Select(copies => copies.Key)
                .ToList();
            var ids = newest.Take(MostChanges).ToList();
            foreach (var view in views)
            {
                await TryRead(view.Dc, () => ReadMissing(view, ids, stop));
            }

            // one that dropped out halfway only has half
            var whole = views.Where(view => !unreadable.ContainsKey(view.Dc.Name)).ToList();
            var names = dcs.Select(dc => dc.Name).ToList();
            var baseDn = views.Count > 0 ? views[0].Ldap.BaseDn : "";
            var changes = ids
                .Select(id => SyncCompare.Compare(
                    id,
                    whole.ToDictionary(view => view.Dc.Name, view => view.Objects.GetValueOrDefault(id), StringComparer.OrdinalIgnoreCase),
                    names,
                    since,
                    baseDn))
                .OfType<SyncChange>()
                .OrderByDescending(change => change.At);
            return new SyncScan([.. changes], unreadable, newest.Count > MostChanges || views.Any(view => view.IsCut));
        }
        finally
        {
            views.ForEach(view => view.Ldap.Dispose());
        }

        async Task TryRead(SyncDc dc, Func<Task> read)
        {
            try
            {
                await read();
            }
            catch (Exception e) when (e is DirectoryProblem or ToolProblem or LdapRefused or TimeoutException or SocketException or IOException)
            {
                unreadable[dc.Name] = e.Message;
            }
        }
    }

    /// <summary>how this domain syncs to Entra ID, from the accounts that leaves in AD. Null when it doesn't</summary>
    public async Task<SyncEntra.Found?> EntraSync(CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var accounts = await ldap.Find(
            ldap.BaseDn,
            "(&(objectCategory=person)(objectClass=user)(sAMAccountName=MSOL_*))",
            true,
            ["description", "userAccountControl", "lastLogonTimestamp"],
            20,
            stop);

        // an old server leaves its account behind, the one that signed in last is the real one
        var connect = accounts
            .Where(IsEnabled)
            .OrderByDescending(row => row.Number("lastLogonTimestamp") ?? 0)
            .Select(row => SyncEntra.Connect(row.Text("description")))
            .FirstOrDefault(found => found is not null);
        if (connect is not null)
        {
            return connect;
        }

        var agents = await ldap.Find(
            ldap.BaseDn,
            "(&(objectClass=msDS-GroupManagedServiceAccount)(|(sAMAccountName=provAgentgMSA*)(sAMAccountName=pGMSA_*)))",
            true,
            ["sAMAccountName", "userAccountControl"],
            5,
            stop);
        return agents.Any(row => IsEnabled(row) && SyncEntra.CloudSyncAccount(row.Text("sAMAccountName")))
            ? new SyncEntra.Found("cloud", null, null)
            : null;
    }

    /// <summary>null without Entra Connect</summary>
    public async Task<string?> EntraServer(CancellationToken stop) =>
        await EntraSync(stop) is { Kind: "connect" } found ? found.Server : null;

    private static bool IsEnabled(LdapRow row) => ((row.Number("userAccountControl") ?? 0) & Disabled) == 0;

    private static SyncDc ToSyncDc(LdapRow row) => new(
        (row.Text("cn") ?? Ldap.Name(row.Dn)).ToUpperInvariant(),
        row.Text("dNSHostName") ?? row.Text("cn") ?? "",
        row.Texts("serverReferenceBL").Select(SiteIn).FirstOrDefault(site => site is not null),
        ((row.Number("userAccountControl") ?? 0) & ReadOnlyDc) != 0);

    // CN=DC01,CN=Servers,CN=the-site,CN=Sites,CN=Configuration and so on
    private static string? SiteIn(string dn)
    {
        var parts = dn.Split(',');
        return parts.Length > 3 && parts[1].Equals("CN=Servers", StringComparison.OrdinalIgnoreCase) ? Ldap.Name(parts[2]) : null;
    }

    private static DateTime LastChange(SyncSeen seen) => seen.Attrs.Values.Select(attribute => attribute.At).DefaultIfEmpty().Max();

    private async Task<DcView> ReadChanged(SyncDc dc, DateTime since, CancellationToken stop)
    {
        var start = since.ToString("yyyyMMddHHmmss.0Z", CultureInfo.InvariantCulture);
        var filter = $"(&(whenChanged>={start})(|(&(objectCategory=person)(objectClass=user))(objectCategory=group)(objectCategory=computer)(objectClass=organizationalUnit)(objectClass=contact)))";
        var ldap = await OpenOn(GetSetup(), dc.Host, stop);
        try
        {
            var rows = await ldap.Find(ldap.BaseDn, filter, true, SyncAttributes, Limit, stop);
            var view = new DcView(dc, ldap, rows.Count >= Limit);
            view.Add(rows);
            return view;
        }
        catch
        {
            ldap.Dispose();
            throw;
        }
    }

    // others listed these but this one didn't, either it doesn't have them or its copy is older
    private static async Task ReadMissing(DcView view, List<string> ids, CancellationToken stop)
    {
        foreach (var some in ids.Where(id => !view.Objects.ContainsKey(id)).Chunk(ObjectsAtOnce))
        {
            var filter = string.Concat(some.Select(id => $"(objectGUID={SyncCompare.Filter(id)})"));
            view.Add(await view.Ldap.Find(view.Ldap.BaseDn, $"(|{filter})", true, SyncAttributes, some.Length, stop));
        }
    }

    private async Task<ILdap> OpenOn(DirectoryToolsFile setup, string host, CancellationToken stop)
    {
        if (setup.ReadOnly)
        {
            return await AsComputer!(setup.Domain!, host, stop) ?? throw new ToolProblem($"Could not read {host} as this computer.");
        }

        var password = secrets.TryDecrypt(setup.Password)
            ?? throw new ToolProblem("The stored service account password could not be decrypted on this server. Enter the service account again in Settings > Active Directory.", StatusCodes.Status409Conflict);
        return await openAs(setup.Domain!, host, $"{setup.Account}@{setup.Domain}", password, stop)
            ?? throw new ToolProblem($"{host} turned down {setup.Account}'s password.");
    }

    private sealed record DcView(SyncDc Dc, ILdap Ldap, bool IsCut)
    {
        public Dictionary<string, SyncSeen> Objects { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Add(List<LdapRow> rows)
        {
            foreach (var row in rows)
            {
                if (GuidOf(row) is { } id)
                {
                    Objects[id] = SyncCompare.Seen(row);
                }
            }
        }
    }
}
