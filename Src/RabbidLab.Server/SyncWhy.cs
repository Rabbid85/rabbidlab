namespace RabbidLab.Server;

/// <summary>why replication failed and what to do about it, from the Windows error codes</summary>
public static class SyncWhy
{
    public const string CheckOnline = "Check that it is online and reachable on the network.";

    public static (string Said, string Advice) Explain(Exception e) => CodeOf(e) switch
    {
        1722 or 1727 or 1753 => (
            "RPC server unavailable",
            "Check that it is online and that the firewall allows TCP 135 and 49152-65535 between sites."),
        8453 or 5 => (
            "Replication access was denied",
            "The service account may not start replication. Give it Replication Synchronization on the domain, Configuration and Schema partitions, or use a domain admin as the service account."),
        1256 => ("The remote system is not available", CheckOnline),
        8524 or 1908 => (
            "DNS name not found",
            "Check its DNS records (_msdcs) and that this server uses the domain's DNS servers."),
        8614 => (
            "Offline longer than the tombstone lifetime",
            "Demote it, clean up its metadata, and promote it again."),
        1326 or 1311 => (
            "The service account's password was rejected",
            "Enter the service account again in Settings > Active Directory."),
        _ when e is TimeoutException => ("Timed out", CheckOnline),
        _ => (
            e.Message.Trim().TrimEnd('.') is { Length: > 0 } said ? said : "Replication failed",
            "Run repadmin /showrepl on this domain controller for details."),
    };

    /// <summary>DC01 for dc01.example.com</summary>
    public static string Short(string host) => host.Split('.')[0].ToUpperInvariant();

    public static string Part(string dn)
    {
        bool Is(string start) => dn.StartsWith(start, StringComparison.OrdinalIgnoreCase);

        return dn switch
        {
            _ when Is("CN=Schema,") => "Schema",
            _ when Is("CN=Configuration,") => "Configuration",
            _ when Is("DC=DomainDnsZones,") => "Domain DNS zones",
            _ when Is("DC=ForestDnsZones,") => "Forest DNS zones",
            _ => "Domain",
        };
    }

    // the directory exceptions each have their own ErrorCode, with nothing in common to cast to
    private static int CodeOf(Exception e) =>
        e.GetType().GetProperty("ErrorCode")?.GetValue(e) is int code ? code : e.HResult & 0xFFFF;
}
