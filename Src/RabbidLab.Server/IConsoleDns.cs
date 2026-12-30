using System.Net;
using System.Net.Sockets;
using RabbidLab.Setup;

namespace RabbidLab.Server;

/// <summary>typed for one change to DNS, never saved</summary>
public sealed record DnsLogin(string Username, string Password);

/// <summary>an alias we added, Target is what it pointed at</summary>
public sealed record DnsAlias(string Name, string Zone, string Server, string Target);

/// <summary>why DNS couldn't be read or changed, in words for the page</summary>
public sealed class DnsProblem(string message) : Exception(message);

/// <summary>where a name goes from this computer</summary>
public enum NameLeads
{
    Nowhere,
    Here,
    Elsewhere,
}

/// <summary>the domain's DNS. Same rules as Setup (DnsPlan): only adds, never changes a record that's there</summary>
public interface IConsoleDns
{
    /// <summary>null when this computer isn't in a domain</summary>
    string? Domain { get; }

    /// <summary>this computer's full name, what an alias points at</summary>
    string Target { get; }

    (NameLeads Leads, string Where) Lookup(string name);

    /// <summary>what's in DNS around a name</summary>
    DnsFacts Read(string name, DnsLogin login);

    /// <summary>add the alias DnsPlan said yes to</summary>
    void Add(DnsFacts facts, string zone, DnsLogin login);

    /// <summary>only when it still points at this computer, says what it did</summary>
    string Remove(DnsAlias alias, DnsLogin login);
}

/// <summary>Docker has no domain and nothing to change</summary>
public sealed class NoConsoleDns : IConsoleDns
{
    private const string NoDomain = "This computer is not joined to a domain.";

    public string? Domain => null;

    public string Target => Environment.MachineName.ToLowerInvariant();

    public (NameLeads Leads, string Where) Lookup(string name)
    {
        try
        {
            var ip = Dns.GetHostAddresses(name).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
            if (ip is null)
            {
                return (NameLeads.Nowhere, "");
            }

            return (ConsoleNames.Ips().Contains(ip) ? NameLeads.Here : NameLeads.Elsewhere, ip);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            return (NameLeads.Nowhere, "");
        }
    }

    public DnsFacts Read(string name, DnsLogin login) => throw new DnsProblem(NoDomain);

    public void Add(DnsFacts facts, string zone, DnsLogin login) => throw new DnsProblem(NoDomain);

    public string Remove(DnsAlias alias, DnsLogin login) => throw new DnsProblem(NoDomain);
}
