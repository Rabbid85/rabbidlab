namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private const string RecycleFeature = "766ddcd8-acd0-445e-f3b9-a7f9b6744f2a";
    private const string DirectoryService = "CN=Directory Service,CN=Windows NT,CN=Services";
    private const string DeletedKinds = "(|(objectClass=user)(objectClass=group)(objectClass=organizationalUnit))";

    private static readonly string[] RestoreAttributes = ["objectClass", "msDS-LastKnownRDN", "lastKnownParent", "objectGUID"];

    public async Task<RecycleState> RecycleBin(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var config = await ad.Connection.ReadConfigDn(stop) ?? "";
        var settings = await ReadRecycleSettings(ad.Connection, config, stop);
        var denied = $"Access denied. {ad.Account} cannot read the Deleted Objects container. By default, only Domain Admins can.";
        try
        {
            var bin = $"CN=Deleted Objects,{ad.BaseDn}";
            var rows = await ad.Connection.FindDeleted(
                bin,
                $"(&(isDeleted=TRUE)(!(isRecycled=TRUE)){DeletedKinds})",
                true,
                ["objectClass", "msDS-LastKnownRDN", "lastKnownParent", "whenChanged", "sAMAccountName"],
                Limit,
                stop);

            // can't even see the bin itself, so it isn't empty, we're just not allowed
            var isDenied = rows.Count == 0
                && (await ad.Connection.FindDeleted(bin, "(objectClass=*)", false, ["cn"], 1, stop)).Count == 0;
            var items = rows
                .Where(row => !IsDeletedObjects(row.Dn))
                .Select(row => ToDeleted(ad, row))
                .OrderByDescending(item => item.Deleted);
            return new RecycleState(settings.IsOn, settings.Lifetime, [.. items], isDenied ? denied : null, rows.Count >= Limit);
        }
        catch (LdapRefused e)
        {
            var problem = e.Code == LdapRefused.InsufficientRights ? denied : $"Active Directory returned an error: {e.Message}.";
            return new RecycleState(settings.IsOn, settings.Lifetime, [], problem);
        }
    }

    private static DeletedObject ToDeleted(AdSession ad, LdapRow row) =>
        new(
            row.Dn,
            row.Text("msDS-LastKnownRDN") ?? NameOfDeleted(row.Dn),
            KindOf(row),
            row.Text("lastKnownParent") is { } parent ? ad.PathOf(parent) : null,
            ReadTime(row.Text("whenChanged")),
            row.Text("sAMAccountName"));

    // AD tacks a line break and an id onto the name
    private static string NameOfDeleted(string dn) => Ldap.Name(dn).Split('\n')[0];

    private static bool IsDeletedObjects(string dn) => dn.StartsWith("CN=Deleted Objects,", StringComparison.OrdinalIgnoreCase);

    /// <summary>both in days</summary>
    internal static async Task<(bool IsOn, int Tombstone, int Lifetime)> ReadRecycleSettings(
        ILdap ldap,
        string config,
        CancellationToken stop)
    {
        var service = await ldap.Read($"{DirectoryService},{config}", ["tombstoneLifetime", "msDS-DeletedObjectLifetime"], stop);
        var feature = await ldap.Read(
            $"CN=Recycle Bin Feature,CN=Optional Features,{DirectoryService},{config}",
            ["msDS-EnabledFeatureBL"],
            stop);
        var isOn = feature?.Texts("msDS-EnabledFeatureBL").Any() == true;
        var tombstone = (int) (service?.Number("tombstoneLifetime") ?? 180);
        var lifetime = (int) (service?.Number("msDS-DeletedObjectLifetime") ?? tombstone);
        return (isOn, tombstone, lifetime);
    }

    public async Task<string> Restore(string dn, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var row = await FindDeletedObject(ad, dn?.Trim() ?? "")
            ?? throw new ToolProblem("The object is no longer in the Recycle Bin.", StatusCodes.Status404NotFound);
        var restored = await RestoreRow(ad, row);
        var kind = KindOf(row);
        var noun = kind == "ou" ? "OU" : kind;
        NoteNoUndo(
            ToChanged(row, kind) with { Dn = restored, Name = Ldap.Name(restored) },
            $"Undoing a restore would delete the {noun} again. Delete the {noun} instead.",
            new ChangeStep("Location", ["Recycle Bin"], [ad.PlaceName(Ldap.Parent(restored))]));
        return restored;
    }

    // asks for the one object, a full bin would cut it off the list
    private static async Task<LdapRow?> FindDeletedObject(AdSession ad, string dn)
    {
        var bin = $"CN=Deleted Objects,{ad.BaseDn}";
        if (!Ldap.Under(dn, bin) || Ldap.Under(bin, dn))
        {
            return null;
        }

        var rows = await ad.Connection.FindDeleted(dn, "(isDeleted=TRUE)", false, RestoreAttributes, 1, ad.Stop);
        return rows.FirstOrDefault();
    }

    /// <summary>puts it back where it was, gives back where that is</summary>
    private static async Task<string> RestoreRow(AdSession ad, LdapRow row)
    {
        var name = row.Text("msDS-LastKnownRDN")
            ?? throw new ToolProblem("Active Directory did not return the object's original name.");
        var parent = row.Text("lastKnownParent")
            ?? throw new ToolProblem("Active Directory did not return the object's original location.");
        if (parent.Contains("\\0ADEL:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolProblem($"The original location ({NameOfDeleted(parent)}) is also deleted. Restore it first.");
        }

        var newDn = $"{(KindOf(row) == "ou" ? "OU" : "CN")}={Ldap.Escape(name)},{parent}";
        CheckScope(ad, newDn);
        try
        {
            await ad.Connection.Restore(row.Dn, newDn, ad.Stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code switch
            {
                LdapRefused.InsufficientRights => $"Access denied. {ad.Account} does not have permission to restore deleted objects. This requires the Reanimate Tombstones right, which Domain Admins have.",
                LdapRefused.EntryExists => $"An object named {name} already exists in {ad.PathOf(parent)}. Rename or move that object first.",
                LdapRefused.NoSuchObject => $"{ad.PathOf(parent)} no longer exists. Restore it first.",
                _ => $"Active Directory returned an error: {e.Message}.",
            });
        }

        return newDn;
    }

    public async Task EnableRecycleBin(string username, string password, CancellationToken stop)
    {
        var domain = GetSetup().Domain!;
        using var ldap = await SignInAs(domain, username, password, stop);
        var config = await ldap.ReadConfigDn(stop)
            ?? throw new ToolProblem("Active Directory did not return its configuration partition.");
        try
        {
            await ldap.Modify("", [new LdapMod(LdapChange.Add, "enableOptionalFeature", $"CN=Partitions,{config}:{RecycleFeature}")], stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code switch
            {
                LdapRefused.InsufficientRights => $"Access denied. {Ldap.Account(username)} does not have permission. Enabling the AD Recycle Bin requires an Enterprise Admin.",
                LdapRefused.AttributeExists => "The AD Recycle Bin is already enabled.",
                _ => $"Active Directory returned an error: {e.Message}. The forest functional level must be Windows Server 2008 R2 or later.",
            });
        }

        NoteNoUndo(
            new ChangedObject(ldap.BaseDn, null, domain, "domain"),
            "The AD Recycle Bin cannot be disabled after it is enabled.",
            new ChangeStep("AD Recycle Bin", ["Disabled"], ["Enabled"]));
    }
}
