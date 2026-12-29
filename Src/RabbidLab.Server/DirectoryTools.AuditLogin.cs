namespace RabbidLab.Server;

public sealed partial class DirectoryTools : IAuditDirectory
{
    private const int NamesAtOnce = 40;

    public string? ServiceAccount => Load() is { Account: { } account, Domain: not null, Scope: not null } ? account : null;

    public async Task<AuditLogin?> AuditLogin(CancellationToken stop)
    {
        var setup = Load();
        if (setup is not { Account: { } account, Domain: { } domain, Scope: not null }
            || secrets.TryDecrypt(setup.Password) is not { } password)
        {
            return null;
        }

        var (_, dcs) = await SyncDcs(stop);
        return new AuditLogin(domain, account, password, dcs);
    }

    public async Task<Dictionary<string, string>> DisplayNames(IReadOnlyCollection<string> usernames, CancellationToken stop)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (usernames.Count == 0)
        {
            return names;
        }

        using var ad = await OpenSession(stop);
        foreach (var some in usernames.Chunk(NamesAtOnce))
        {
            var filter = string.Concat(some.Select(username => $"(sAMAccountName={ActiveDirectory.Escape(username)})"));
            foreach (var row in await ad.FindAll($"(|{filter})", "sAMAccountName", "displayName"))
            {
                if (row.Text("sAMAccountName") is { } username && row.Text("displayName") is { Length: > 0 } name)
                {
                    names[username] = name;
                }
            }
        }

        return names;
    }
}
