using System.Net;
using System.Net.NetworkInformation;

namespace RabbidLab.Server;

/// <summary>where a computer started from the boot media may reach this server</summary>
public static class ServerAddresses
{
    private const int HttpsPort = 443;

    /// <summary>the address this browser uses, null when no other computer could use it</summary>
    public static string? InUse(HttpContext context)
    {
        var host = context.Request.Host;
        return context.Request.Scheme == "https" && host.HasValue && !IsThisComputer(host.Host)
            ? $"https://{host.Value!.ToLowerInvariant()}"
            : null;
    }

    private static bool IsThisComputer(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>every address to try, in order: the one in use now, the names from Settings, this server's names, its IP addresses</summary>
    public static List<string> All(HttpContext context, ConsoleNames names)
    {
        var machine = Environment.MachineName.ToLowerInvariant();
        var domain = IPGlobalProperties.GetIPGlobalProperties().DomainName.ToLowerInvariant();
        List<string> hosts = [.. names.All().Select(name => name.Full.ToLowerInvariant())];
        if (domain.Length > 0)
        {
            hosts.Add($"{machine}.{domain}");
        }
        hosts.Add(machine);
        hosts.AddRange(ConsoleNames.Ips().Select(address => address.ToLowerInvariant()));

        var port = context.Request.Host.Port ?? HttpsPort;
        var ending = port == HttpsPort ? "" : $":{port}";
        List<string> addresses = [.. hosts.Select(host => $"https://{host}{ending}")];
        if (InUse(context) is { } inUse)
        {
            addresses.Insert(0, inUse);
        }
        return [.. addresses.Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
