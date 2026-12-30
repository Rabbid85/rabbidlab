using System.Net;

namespace RabbidLab.Server;

/// <summary>what one address told us</summary>
public sealed record NetFacts(string Ip)
{
    public int? Ping { get; init; }
    public int? Ttl { get; init; }
    public string? Mac { get; init; }
    public string? Dns { get; init; }
    public string? NetBios { get; init; }
    public List<int> Ports { get; init; } = [];
    public string? SnmpDescr { get; init; }
    public string? SnmpName { get; init; }
    public bool IsGateway { get; init; }
    public string? Os { get; init; }
    public NetSays? Says { get; init; }

    /// <summary>it answered, then took too long over the questions</summary>
    public bool RanOutOfTime { get; init; }

    public string? Name => HostName(Dns) ?? NetBios ?? HostName(SnmpName);

    public string NameFrom
    {
        get
        {
            if (HostName(Dns) is not null)
            {
                return "DNS";
            }
            return NetBios is not null ? "NetBIOS" : "SNMP";
        }
    }

    private static string? HostName(string? name) =>
        string.IsNullOrWhiteSpace(name) || IPAddress.TryParse(name, out _) ? null : name.Split('.')[0];
}

/// <summary>what a device says about itself</summary>
public sealed record NetSays(string? Title, string? Html, string? Certificate, string? Ssh);
