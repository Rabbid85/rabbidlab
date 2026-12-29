namespace RabbidLab.Server;

/// <summary>domain settings, the audit, the Recycle Bin and the attribute browser</summary>
public interface IDirectoryExtras
{
    Task<List<AdSetting>> DomainSettings(CancellationToken stop);

    /// <summary>the ones print servers published in AD</summary>
    Task<(List<AdPrinter> Printers, bool More)> Printers(CancellationToken stop);

    /// <summary>servers that signed in lately, plus anything that published a printer</summary>
    Task<List<AdServer>> PrintServerCandidates(CancellationToken stop);

    /// <summary>needs a domain admin, we don't keep the password</summary>
    Task<List<AdSetting>> SetDomainSetting(
        string key,
        string value,
        string username,
        string password,
        CancellationToken stop);

    /// <summary>More means AD had more than it sent, so some are missing</summary>
    Task<(List<AdChange> Changes, bool More)> Changes(int days, CancellationToken stop);

    /// <summary>for a History tab, null when nothing changed</summary>
    Task<AdChange?> ChangesOf(string dn, int days, CancellationToken stop);

    Task<RecycleState> RecycleBin(CancellationToken stop);

    /// <summary>gives back where it went</summary>
    Task<string> Restore(string dn, CancellationToken stop);

    /// <summary>needs an Enterprise Admin, and there's no turning it off again</summary>
    Task EnableRecycleBin(string username, string password, CancellationToken stop);

    Task<AdPlace> Browse(string? dn, CancellationToken stop);

    /// <summary>for setup, before there's a service account</summary>
    Task<AdPlace> BrowseAs(
        string? domain,
        string username,
        string password,
        string? dn,
        CancellationToken stop);

    /// <summary>for setup, read as this computer so nobody has to type a password</summary>
    Task<List<AdAccountHit>> LookAccounts(
        string? domain,
        string? search,
        string? place,
        CancellationToken stop);

    /// <summary>for setup, read as this computer too</summary>
    Task<List<AdOu>> LookPlaces(string? domain, CancellationToken stop);

    Task<AdObject> Attributes(string dn, CancellationToken stop);

    Task<List<AdMember>> FindAnything(string? search, CancellationToken stop);

    /// <summary>no values clears it, gives back the object as it is now</summary>
    Task<AdObject> SetAttribute(
        string dn,
        string name,
        List<string?> values,
        CancellationToken stop);
}
