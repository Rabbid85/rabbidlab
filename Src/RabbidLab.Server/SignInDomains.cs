using Microsoft.Extensions.Caching.Memory;

namespace RabbidLab.Server;

/// <summary>which domains people can sign in from, the domain gets asked again after ten minutes</summary>
public sealed class SignInDomains(IDirectory directory, IMemoryCache cache)
{
    // for a domain that won't say when it locks, one less than the usual five
    private const int UnknownThreshold = 4;

    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(10);

    /// <summary>ours, the rest of its forest and whatever it trusts</summary>
    public async Task<IReadOnlyList<DomainName>> All(string setUp, CancellationToken stop) =>
        await cache.GetOrCreateAsync($"signin.domains:{setUp}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = KeepFor;
            return await directory.Domains(setUp, stop);
        }) ?? [new DomainName(setUp, null)];

    /// <summary>any other domain could be somebody's own, waiting for passwords</summary>
    public async Task<bool> IsAllowed(string domain, string setUp, CancellationToken stop) =>
        domain == setUp || (await All(setUp, stop)).Any(known => known.Name == domain);

    /// <summary>wrong passwords before we lock the name, one less than the domain would take. Fine-grained policies aren't read</summary>
    public async Task<int> MostTries(string domain, int own, CancellationToken stop)
    {
        var threshold = await cache.GetOrCreateAsync($"signin.lockout:{domain}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = KeepFor;
            return await directory.LockoutThreshold(domain, stop);
        });
        return threshold switch
        {
            > 0 => Math.Clamp(threshold.Value - 1, 1, own),

            // this one never locks anybody
            0 => own,
            _ => Math.Min(own, UnknownThreshold),
        };
    }

    public static string Clean(string? domain) => domain?.Trim().TrimEnd('.').ToLowerInvariant() ?? "";

    /// <summary>null when it could be one</summary>
    public static string? Problem(string? domain)
    {
        var name = Clean(domain);
        return name.Contains('.') && Uri.CheckHostName(name) == UriHostNameType.Dns
            ? null
            : "Enter the fully qualified domain name, such as home.lan.";
    }

    /// <summary>nothing typed is fine, that's Automatic</summary>
    public static string? ServerProblem(string? server) =>
        string.IsNullOrWhiteSpace(server)
        || Uri.CheckHostName(server.Trim()) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            ? null
            : "That is not a valid domain controller name.";

    public static string NotTrusted(string domain, string setUp) =>
        $"{domain} is not in the {setUp} forest and {setUp} has no trust with it. Accounts from {domain} cannot sign in.";

    /// <summary>bob, or bob@lab.contoso.com when that isn't the domain we were set up with, there can be two bobs</summary>
    public static string UsernameOf(string account, string domain, string setUp) => domain == setUp ? account : $"{account}@{domain}";

    /// <summary>bob again from bob@lab.contoso.com</summary>
    public static string AccountOf(string username, string domain) =>
        username.EndsWith($"@{domain}", StringComparison.OrdinalIgnoreCase) ? username[..^(domain.Length + 1)] : username;
}
