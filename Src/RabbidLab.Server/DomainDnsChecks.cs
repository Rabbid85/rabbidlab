namespace RabbidLab.Server;

/// <summary>DNS zones AD keeps, read off their own settings</summary>
internal static class DomainDnsChecks
{
    // from DNS_RPC_PROPERTY
    private const int AllowUpdate = 0x02;
    private const int Aging = 0x10;
    private const int HeaderLength = 20;

    public static Task Run(DomainReport report) => report.Try("dnsupdate", "DNS zones", () => Check(report));

    private static async Task Check(DomainReport report)
    {
        var zones = await FindZones(report);
        report.AddFound(
            new DomainCheck
            {
                Key = "dnsupdate",
                Name = "DNS zones allowing nonsecure updates",
                One = "zone",
                Many = "zones",
                Recommended = "Secure only",
                About = "Anyone on the network can change records in these zones, including domain controller records.",
                Fix = "Set dynamic updates to \"Secure only\" in DNS Manager.",
            },
            Pick(zones, zone => ReadProperty(zone, AllowUpdate) == 1, "Nonsecure and secure updates allowed"));
        report.AddFound(
            new DomainCheck
            {
                Key = "dnsaging",
                Name = "DNS zones without aging",
                One = "zone",
                Many = "zones",
                Recommended = "Aging enabled, with scavenging on one DNS server",
                About = "Stale records accumulate and resolve to the wrong computers.",
                Fix = "Enable aging on the zone and scavenging on one DNS server.",
                Tone = "warn",
            },
            Pick(zones, zone => ReadProperty(zone, Aging) is null or 0, "Aging disabled"));
    }

    private static List<AdMember> Pick(List<LdapRow> zones, Func<LdapRow, bool> isBad, string why) =>
        [.. zones.Where(isBad).Select(zone => new AdMember(zone.Dn, zone.Text("dc") ?? Ldap.Name(zone.Dn), "zone", null, why))];

    private static async Task<List<LdapRow>> FindZones(DomainReport report)
    {
        var forest = report.Root?.Text("rootDomainNamingContext") ?? report.Ad.BaseDn;
        var zones = new List<LdapRow>();
        foreach (var partition in new[] { $"DC=DomainDnsZones,{report.Ad.BaseDn}", $"DC=ForestDnsZones,{forest}" })
        {
            try
            {
                zones.AddRange(await report.Ad.Connection.Find(
                    partition,
                    "(objectClass=dnsZone)",
                    true,
                    ["dc", "dNSProperty"],
                    500,
                    report.Ad.Stop));
            }
            catch (LdapRefused)
            {
                // not every DC has both of them
            }
        }

        return [.. zones.Where(IsRealZone)];
    }

    // DNS keeps its root hints and its trust anchors in there too
    private static bool IsRealZone(LdapRow zone) =>
        zone.Text("dc") is { } name && name != "RootDNSServers" && !name.StartsWith("..", StringComparison.Ordinal);

    // null when the zone doesn't have it, the value sits after a 20 byte header
    private static long? ReadProperty(LdapRow zone, int id)
    {
        var bytes = zone
            .AllBytes("dNSProperty")
            .FirstOrDefault(property => property.Length > HeaderLength && BitConverter.ToInt32(property, 16) == id);
        if (bytes is null)
        {
            return null;
        }

        var length = BitConverter.ToInt32(bytes, 0);
        if (length >= 4 && bytes.Length >= HeaderLength + 4)
        {
            return BitConverter.ToUInt32(bytes, HeaderLength);
        }

        return length >= 1 ? bytes[HeaderLength] : null;
    }
}
