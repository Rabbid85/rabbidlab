using Microsoft.Extensions.Caching.Memory;

namespace RabbidLab.Server;

/// <summary>somebody who is an administrator through a domain group</summary>
public sealed record AdminPerson(string Account, string? Name, bool Enabled);

/// <summary>More means there were more people than we read</summary>
public sealed record AdminGroup(List<AdminPerson> People, bool More);

public interface IAdminGroups
{
    /// <summary>by SID, null when AD can't be read from here</summary>
    Task<Dictionary<string, AdminGroup>?> People(IReadOnlyCollection<string> sids, CancellationToken stop);
}

/// <summary>opens the domain groups in Administrators, as this computer so it works without a service account</summary>
public sealed class AdminGroups(
    IDirectoryTools tools,
    IDomainFinder finder,
    IMemoryCache cache,
    ILogger<AdminGroups> log) : IAdminGroups
{
    private const int MaxPeople = 500;
    private const int MaxGroups = 50;

    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    public async Task<Dictionary<string, AdminGroup>?> People(IReadOnlyCollection<string> sids, CancellationToken stop)
    {
        var groups = new Dictionary<string, AdminGroup>(StringComparer.OrdinalIgnoreCase);
        var unknown = new List<string>();
        foreach (var sid in sids.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (cache.TryGetValue(KeyOf(sid), out AdminGroup? cached) && cached is not null)
            {
                groups[sid] = cached;
            }
            else
            {
                unknown.Add(sid);
            }
        }

        var isRead = unknown.Count == 0 || await TryRead(unknown, groups, stop);
        return isRead || groups.Count > 0 ? groups : null;
    }

    private async Task<bool> TryRead(List<string> sids, Dictionary<string, AdminGroup> groups, CancellationToken stop)
    {
        if (tools.Domain is not { } domain)
        {
            return false;
        }

        try
        {
            using var ldap = await Ldap.OpenAnonymous(domain, await finder.Host(domain, null, stop), stop);
            if (ldap is null)
            {
                return false;
            }

            foreach (var sid in sids.Take(MaxGroups))
            {
                // null for a group in another domain, or one that's gone
                if (await ReadGroup(ldap, sid, stop) is { } group)
                {
                    cache.Set(KeyOf(sid), group, Fresh);
                    groups[sid] = group;
                }
            }

            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogInformation("Couldn't read the domain groups in Administrators from {Domain}: {Problem}", domain, e.Message);
            return false;
        }
    }

    private static async Task<AdminGroup?> ReadGroup(ILdap ldap, string sid, CancellationToken stop)
    {
        var group = await ldap.FindFirst($"(&(objectClass=group)(objectSid={Ldap.EscapeFilter(sid)}))", ["cn"], stop);
        if (group is null)
        {
            return null;
        }

        // Domain Users only has people through their primary group
        var rid = Ldap.EscapeFilter(sid[(sid.LastIndexOf('-') + 1)..]);
        var inGroup = $"(memberOf:1.2.840.113556.1.4.1941:={Ldap.EscapeFilter(group.Dn)})";
        var rows = await ldap.Find(
            ldap.BaseDn,
            $"(&{DomainFilters.People}(|{inGroup}(primaryGroupID={rid})))",
            true,
            ["sAMAccountName", "displayName", "userAccountControl"],
            MaxPeople + 1,
            stop);
        var people = rows
            .Where(row => row.Text("sAMAccountName") is { Length: > 0 })
            .Take(MaxPeople)
            .Select(ToPerson)
            .OrderBy(person => person.Name ?? person.Account, StringComparer.OrdinalIgnoreCase);
        return new AdminGroup([.. people], rows.Count > MaxPeople);
    }

    private static AdminPerson ToPerson(LdapRow row)
    {
        var isDisabled = ((row.Number("userAccountControl") ?? 0) & AccountFlags.Disabled) != 0;
        return new AdminPerson(row.Text("sAMAccountName")!, row.Text("displayName"), !isDisabled);
    }

    private static string KeyOf(string sid) => "admin-group:" + sid.ToUpperInvariant();
}
