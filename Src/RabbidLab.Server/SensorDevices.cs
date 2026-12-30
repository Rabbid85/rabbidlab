namespace RabbidLab.Server;

/// <summary>a host as the vCenter behind that sensor sees it</summary>
public sealed record LentHost(Sensor From, HostReading Host);

/// <summary>which sensors are the same device, such as a server, its web page and its iDRAC</summary>
public sealed class SensorDevices
{
    // shorter ones are things like None or 0000
    private const int ShortestSerial = 6;

    private readonly Dictionary<string, string> joined = [];
    private readonly Dictionary<string, Sensor> heads = [];
    private readonly Dictionary<string, LentHost> lent = [];

    public SensorDevices(List<Sensor> sensors, Func<Sensor, DeviceReading?> readingOf)
    {
        foreach (var sensor in sensors)
        {
            joined[sensor.Id] = sensor.Id;
        }

        LendHosts(sensors, readingOf);
        JoinPicked(sensors);
        var free = sensors.Where(sensor => sensor.PartOf != sensor.Id).ToList();
        JoinSameHost(free);
        JoinSameSerial(free, sensor => readingOf(sensor) ?? LentTo(sensor)?.Host.Reading);

        foreach (var device in sensors.GroupBy(sensor => Root(sensor.Id)))
        {
            heads[device.Key] = PickHead(device, readingOf);
        }
    }

    /// <summary>the sensor that names the device and has its group</summary>
    public Sensor HeadOf(Sensor sensor) => heads[Root(sensor.Id)];

    /// <summary>what a vCenter knows about a host that has no sign-in of its own</summary>
    public LentHost? LentTo(Sensor sensor) => lent.GetValueOrDefault(sensor.Id);

    /// <summary>host name or address, without the rest of a page's URL</summary>
    public static string HostOf(Sensor sensor)
    {
        var target = sensor.Target.Contains("://", StringComparison.Ordinal) ? sensor.Target : $"tcp://{sensor.Target}";
        return Uri.TryCreate(target, UriKind.Absolute, out var address) ? address.Host.ToLowerInvariant() : "";
    }

    // a NAS can have ten apps on other ports, those are not the NAS
    private static bool IsMainPage(Sensor sensor) =>
        sensor.Kind == "web" && Uri.TryCreate(sensor.Target, UriKind.Absolute, out var address) && address.IsDefaultPort;

    private void LendHosts(List<Sensor> sensors, Func<Sensor, DeviceReading?> readingOf)
    {
        var hosts = new Dictionary<string, LentHost>(StringComparer.OrdinalIgnoreCase);
        foreach (var sensor in sensors)
        {
            foreach (var host in readingOf(sensor)?.Hosts ?? [])
            {
                foreach (var address in host.Addresses)
                {
                    hosts.TryAdd(address, new LentHost(sensor, host));
                }
            }
        }

        foreach (var sensor in sensors.Where(IsMainPage))
        {
            if (hosts.TryGetValue(HostOf(sensor), out var host))
            {
                lent[sensor.Id] = host;
            }
        }
    }

    private void JoinPicked(List<Sensor> sensors)
    {
        foreach (var sensor in sensors.Where(sensor => sensor.PartOf is not null && joined.ContainsKey(sensor.PartOf)))
        {
            Join(sensor.Id, sensor.PartOf!);
        }
    }

    private void JoinSameHost(List<Sensor> sensors)
    {
        var pages = sensors.Where(sensor => sensor.Kind == "web").ToList();
        foreach (var sensor in sensors.Where(sensor => SensorKinds.HasCertificate(sensor.Kind)))
        {
            foreach (var page in pages.Where(page => IsPageOf(page, sensor)))
            {
                Join(sensor.Id, page.Id);
            }
        }
    }

    private static bool IsPageOf(Sensor page, Sensor sensor) =>
        HostOf(page) == HostOf(sensor)
        && (IsMainPage(page) || new Uri(page.Target).Port == new Uri(SensorKinds.AddressOf(sensor)).Port);

    private void JoinSameSerial(List<Sensor> sensors, Func<Sensor, DeviceReading?> readingOf)
    {
        var servers = sensors.Where(sensor => sensor.Kind != "hw").ToList();
        foreach (var controller in sensors.Where(sensor => sensor.Kind == "hw"))
        {
            var serials = SerialsOf(readingOf(controller));
            var server = servers.Find(sensor => SerialsOf(readingOf(sensor)).Overlaps(serials));
            if (server is not null)
            {
                Join(controller.Id, server.Id);
            }
        }
    }

    private static HashSet<string> SerialsOf(DeviceReading? reading) =>
        new((reading?.Serials ?? []).Where(IsSerial), StringComparer.OrdinalIgnoreCase);

    private static bool IsSerial(string serial) =>
        serial.Length >= ShortestSerial && serial.Any(char.IsAsciiDigit) && serial.Distinct().Count() > 2;

    private void Join(string one, string other) => joined[Root(one)] = Root(other);

    private string Root(string id)
    {
        while (joined[id] != id)
        {
            id = joined[id];
        }
        return id;
    }

    // the server before its iDRAC, and its page before the sign-in because people named that one themselves
    private Sensor PickHead(IEnumerable<Sensor> device, Func<Sensor, DeviceReading?> readingOf)
    {
        var sensors = device.ToList();
        var hosts = sensors.Where(sensor => SensorKinds.ReadsDevice(sensor.Kind)).Select(HostOf).ToHashSet();
        return sensors
            .OrderBy(sensor => sensor.PartOf is not null && sensor.PartOf != sensor.Id)
            .ThenBy(sensor => !hosts.Contains(HostOf(sensor)) && !lent.ContainsKey(sensor.Id))
            .ThenBy(sensor => sensor.Kind != "web")
            .ThenBy(sensor => readingOf(sensor) is null)
            .ThenBy(sensor => sensor.Added)
            .First();
    }
}
