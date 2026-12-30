namespace RabbidLab.Server;

/// <summary>what the Network page reads</summary>
public sealed partial class NetworkScan
{
    /// <summary>covered are the ranges of the jobs that are on, jobs goes out as it is</summary>
    public object View(bool canSeeCommunity, IReadOnlyList<NetRange> covered, object? jobs = null)
    {
        var network = Read();
        var progress = current;
        var chosen = network.Chosen is null ? [] : ScanSteps.Ranges(network.Chosen);
        var ranges = covered.Concat(chosen).Concat(progress?.Ranges ?? []).DistinctBy(range => range.Cidr);
        var computers = clients.All()
            .Where(client => client.Approved is not null)
            .DistinctBy(client => client.Computer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(client => client.Computer, client => client.Id, StringComparer.OrdinalIgnoreCase);

        return new
        {
            devices = network.Devices
                .OrderBy(device => Cidr.Number(device.Ip) ?? uint.MaxValue)
                .Select(device => DeviceView(device, computers.GetValueOrDefault(device.Custom ?? device.Name ?? ""))),
            ranges = ranges.Select(range => new
            {
                id = range.Cidr,
                range.Name,
                range.Cidr,
                size = Cidr.Size(range.Cidr),
                done = progress?.Done.GetValueOrDefault(range.Cidr),
                at = progress?.At.GetValueOrDefault(range.Cidr),
                last = network.Scanned.TryGetValue(range.Cidr, out var last) ? last : (DateTime?) null,
            }),
            scan = progress is null ? null : ProgressView(progress),
            lastScan = network.LastScan,
            chosen = network.Chosen,
            community = canSeeCommunity ? network.Community : null,
            jobs,
        };
    }

    private static object DeviceView(NetDevice device, string? client) => new
    {
        device.Id,
        device.Ip,
        device.Mac,
        name = device.Custom ?? device.Name,
        reported = device.Name,
        device.NameFrom,
        device.Vendor,
        kind = device.CustomKind ?? device.Kind,
        detected = device.Kind,
        device.Why,
        device.Os,
        custom = device.Custom is not null || device.CustomKind is not null,
        device.Ports,
        device.Ping,
        device.Ttl,
        device.Snmp,
        device.First,
        device.Last,
        isNew = device.New,
        device.Online,
        device.Range,
        device.Page,
        device.Certificate,
        device.Ssh,
        device.Product,
        device.Supplies,
        client,
        managed = client is not null,
    };

    private static object ProgressView(ScanProgress progress) => new
    {
        progress.By,
        progress.Started,
        ranges = progress.Ranges.Select(range => range.Cidr),
        found = progress.Up.Count,
        asked = progress.Asked,
        progress.Identifying,
        busy = progress.Busy.Keys.ToList(),
        up = progress.Up.Keys.ToList(),
    };
}
