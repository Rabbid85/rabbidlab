using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using DnsClient;
using Microsoft.Extensions.Caching.Memory;

namespace RabbidLab.Server;

/// <summary>looks in DNS for the domains this server's own name and network cards point at</summary>
public sealed partial class DomainFinder(IMemoryCache cache) : IDomainFinder
{
    private const int LdapPort = 389;
    private const int MostControllers = 50;
    private const int MostDomains = 12;
    private const string ResolverFile = "/etc/resolv.conf";

    private static readonly LookupClient Dns = new(new LookupClientOptions { Timeout = TimeSpan.FromSeconds(2), Retries = 1, UseCache = true });

    public async Task<IReadOnlyList<string>> Domains(CancellationToken stop) =>
        await cache.GetOrCreateAsync<IReadOnlyList<string>>("domains", async entry =>
        {
            var candidates = Candidates();
            var controllers = await Task.WhenAll(candidates.Select(domain => ControllersInDns(domain, stop)));
            List<string> domains = [.. candidates.Where((_, index) => controllers[index].Count > 0)];
            entry.AbsoluteExpirationRelativeToNow = KeepFor(domains.Count);
            return domains;
        }) ?? [];

    public async Task<IReadOnlyList<FoundController>> Controllers(string domain, CancellationToken stop) =>
        await cache.GetOrCreateAsync<IReadOnlyList<FoundController>>("controllers:" + domain.ToLowerInvariant(), async entry =>
        {
            var hosts = await ControllersInDns(domain, stop);
            var tried = await Task.WhenAll(hosts.Take(MostControllers).Select(Try));
            entry.AbsoluteExpirationRelativeToNow = KeepFor(tried.Count(controller => controller.Online));
            return tried
                .OrderByDescending(controller => controller.Online)
                .ThenBy(controller => controller.Ms ?? int.MaxValue)
                .ThenBy(controller => controller.Name)
                .ToList();
        }) ?? [];

    public async Task<NoController?> WhyNone(string domain, IReadOnlyList<FoundController> found, CancellationToken stop)
    {
        if (found.Any(controller => controller.Online))
        {
            return null;
        }

        var hosts = found.Take(5).Select(controller => controller.Name).ToList();
        var resolved = await Task.WhenAll(hosts.Select(host => Resolves(host, stop)));
        var unresolved = hosts.Where((_, index) => !resolved[index]).FirstOrDefault();
        return NoController.For(new ControllerSearch(domain, Environment.MachineName, ConnectedVpn(), found.Count, unresolved));
    }

    // nothing found can be DNS hanging for a moment, so that's asked again soon
    private static TimeSpan KeepFor(int found) => found > 0 ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(5);

    // a dial-up style connection or an adapter we know
    private static string? ConnectedVpn()
    {
        var vpn = Cards().FirstOrDefault(card =>
            card.NetworkInterfaceType == NetworkInterfaceType.Ppp || VpnName().IsMatch($"{card.Name} {card.Description}"));
        return vpn?.Name;
    }

    [GeneratedRegex(@"\bvpn\b|wireguard|wintun|openvpn|tap-windows|anyconnect|globalprotect|fortinet|forticlient|zscaler|pulse secure|nordlynx", RegexOptions.IgnoreCase)]
    private static partial Regex VpnName();

    private static List<NetworkInterface> Cards()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(card => card.OperationalStatus == OperationalStatus.Up)];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    // Windows' own lookup, so it's the answer a connection would get
    private static async Task<bool> Resolves(string host, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var addresses = await System.Net.Dns.GetHostAddressesAsync(host, limit.Token);
            return addresses.Length > 0;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    private static List<string> Candidates()
    {
        List<string> names = [Addresses.ComputerDomain()];
        names.AddRange(Cards().Select(card => card.GetIPProperties().DnsSuffix));
        if (File.Exists(ResolverFile))
        {
            names.AddRange(File.ReadLines(ResolverFile).SelectMany(SearchDomains));
        }

        return names
            .Select(name => (name ?? "").Trim().TrimEnd('.').ToLowerInvariant())
            .Where(name => name.Contains('.') && Uri.CheckHostName(name) == UriHostNameType.Dns)
            .SelectMany(WithParents)
            .Distinct()
            .Take(MostDomains)
            .ToList();
    }

    // "search contoso.com lab.contoso.com" or "domain contoso.com"
    private static IEnumerable<string> SearchDomains(string line)
    {
        var words = line.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries);
        return words is ["search" or "domain", ..] ? words.Skip(1) : [];
    }

    private static IEnumerable<string> WithParents(string domain)
    {
        for (var name = domain; name.Contains('.'); name = name[(name.IndexOf('.') + 1)..])
        {
            yield return name;
        }
    }

    private static async Task<IReadOnlyList<string>> ControllersInDns(string domain, CancellationToken stop)
    {
        try
        {
            var answer = await Dns.QueryAsync($"_ldap._tcp.dc._msdcs.{domain}", QueryType.SRV, cancellationToken: stop);
            return answer.Answers.SrvRecords()
                .OrderBy(record => record.Priority)
                .ThenByDescending(record => record.Weight)
                .Select(record => record.Target.Value.TrimEnd('.').ToLowerInvariant())
                .Where(host => host.Length > 0)
                .Distinct()
                .ToList();
        }

        // a timeout is no answer, but a cancelled request must not end up in the cache
        catch (Exception e) when (e is DnsResponseException or SocketException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return [];
        }
    }

    private static async Task<FoundController> Try(string host)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        var watch = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, LdapPort, limit.Token);
            return new FoundController(host, true, (int) Math.Max(1, watch.ElapsedMilliseconds));
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return new FoundController(host, false, null);
        }
    }
}
