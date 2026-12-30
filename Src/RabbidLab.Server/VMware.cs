using System.Diagnostics;
using System.Globalization;

namespace RabbidLab.Server;

/// <summary>vCenter or a single ESXi host. A read-only user is enough</summary>
public static class VMware
{
    public static readonly string[] Parts = ["hosts", "space", "alarms", "memory"];

    private const double Mebibyte = 1024 * 1024;

    private static readonly string[] HostProperties =
    [
        "name",
        "runtime.connectionState",
        "overallStatus",
        "summary.config.product.fullName",
        "summary.hardware.model",
        "summary.hardware.uuid",
        "summary.hardware.otherIdentifyingInfo",
        "summary.hardware.memorySize",
        "summary.hardware.numCpuCores",
        "summary.hardware.cpuMhz",
        "summary.quickStats.overallCpuUsage",
        "summary.quickStats.overallMemoryUsage",
        "summary.quickStats.uptime",
        "config.network.vnic",
    ];

    private static readonly string[] StoreProperties =
        ["name", "summary.capacity", "summary.freeSpace", "summary.accessible", "summary.type", "host"];

    private static readonly string[] VmProperties =
    [
        "name",
        "runtime.powerState",
        "runtime.host",
        "runtime.maxCpuUsage",
        "summary.config.template",
        "summary.config.memorySizeMB",
        "summary.quickStats.overallCpuUsage",
        "summary.quickStats.hostMemoryUsage",
    ];

    public static async Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop)
    {
        using var device = new DeviceHttp(sensor.Pin, sensor.Trying, TimeSpan.FromSeconds(30));
        var watch = Stopwatch.StartNew();
        try
        {
            var vsphere = await VSphere.Connect(device.Http, SensorKinds.AddressOf(sensor) + "/sdk", stop);
            await vsphere.SignIn(login, stop);
            try
            {
                return await Read(vsphere, sensor, login, device.Expires, stop) with
                {
                    Ms = (int) watch.ElapsedMilliseconds,
                    Pin = device.Offer,
                };
            }
            finally
            {
                // or every check leaves a session behind
                await DeviceHttp.SignOut(vsphere.SignOut);
            }
        }
        catch (VSphereFault fault)
        {
            return device.Failed(fault.Code == "InvalidLogin"
                ? "Sign-in failed: check the username and password"
                : $"vSphere error: {fault.Message}");
        }
        catch (Exception e) when (device.Explain(e) is { } reason)
        {
            return device.Failed(reason);
        }
    }

    private static async Task<Probe> Read(
        VSphere vsphere,
        Sensor sensor,
        Login login,
        DateTime? certificateExpires,
        CancellationToken stop)
    {
        var inventory = new Inventory(
            await vsphere.List("HostSystem", HostProperties, stop),
            await vsphere.List("Datastore", StoreProperties, stop),
            [.. (await vsphere.List("VirtualMachine", VmProperties, stop)).Where(vm => vm.Text("summary.config.template") != "true")],
            sensor.WarnFree ?? SensorKinds.WarnFree);
        var alarms = await vsphere.AlarmColors(stop);

        // a single host doesn't need a cluster around it
        var reading = vsphere.IsVCenter || inventory.Hosts.Count != 1
            ? ReadCluster(inventory, vsphere.Product, AlarmsPart(alarms), certificateExpires)
            : ReadHost(inventory.Hosts[0], inventory);

        var parts = new List<ProbePart>();
        if (inventory.Hosts.Count > 0)
        {
            parts.Add(HostsPart(inventory.Hosts));
        }
        var spaces = reading.Stores.Select(store => (store.Name, (double?) store.Size, (double?) (store.Size - store.Used)));
        if (ProbePart.Space(spaces, inventory.WarnFree) is { } space)
        {
            parts.Add(space with { Name = "Datastore free space" });
        }
        parts.Add(AlarmsPart(alarms));
        if (FullestMemory(reading) is { } memory)
        {
            parts.Add(memory);
        }

        var hosts = PlainText.Count(inventory.Hosts.Count, "host", "hosts");
        var stores = PlainText.Count(inventory.Stores.Count, "datastore", "datastores");
        return Probe.OfParts(sensor, parts, 0) with
        {
            Title = $"Signed in to {vsphere.Product}",
            Detail = $"{hosts} · {stores} · as {login.Username}",
            Reading = reading,
        };
    }

    // one full host is a problem, also when the rest of the cluster has room
    private static ProbePart? FullestMemory(DeviceReading reading)
    {
        var fullest = reading.Hosts.Where(host => host.Reading.Memory is not null).MaxBy(host => host.Reading.Memory!.Percent);
        if (fullest is null)
        {
            return reading.Memory?.AsPart();
        }
        var part = fullest.Reading.Memory!.AsPart();
        return part with { Now = $"{fullest.Name} {part.Now}" };
    }

    // --- what it has ---
    private sealed record Inventory(List<VSphereItem> Hosts, List<VSphereItem> Stores, List<VSphereItem> Vms, int WarnFree);

    private static DeviceReading ReadCluster(Inventory inventory, string product, ProbePart alarms, DateTime? certificateExpires)
    {
        var hosts = inventory.Hosts.Select(host => (Host: host, Reading: ReadHost(host, inventory))).ToList();
        var memories = hosts.Select(host => host.Reading.Memory).OfType<MemoryReading>().ToList();
        var mhz = inventory.Hosts.Sum(MhzOf);
        var on = inventory.Vms.Count(IsOn);

        var facts = new List<Fact>
        {
            new("Hosts connected", $"{inventory.Hosts.Count(IsConnected)} of {inventory.Hosts.Count}"),
            new("Virtual machines", $"{on} on, {inventory.Vms.Count - on} off"),
            new("Triggered alarms", alarms.Now),
        };
        if (certificateExpires is { } expires)
        {
            facts.Add(new Fact("Certificate expires", expires.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)));
        }

        return new DeviceReading
        {
            Os = product,
            StoresName = "Datastores",
            Stores = [.. inventory.Stores.Where(IsReachable).Select(store => ReadStore(store, inventory.WarnFree))],
            Memory = memories.Count == 0 ? null : new MemoryReading(
                memories.Sum(memory => memory.Total),
                [
                    .. memories.SelectMany(memory => memory.Parts)
                        .GroupBy(part => part.Name)
                        .Select(same => new MemoryPart(same.Key, same.Sum(part => part.Size))),
                ]),
            Cpu = mhz == 0 ? null : 100 * inventory.Hosts.Sum(host => host.Number("summary.quickStats.overallCpuUsage") ?? 0) / mhz,
            Cores = (int) inventory.Hosts.Sum(host => host.Number("summary.hardware.numCpuCores") ?? 0),
            FactsName = "Cluster",
            Facts = facts,
            Vms = [.. inventory.Vms.Select(ReadVm)],
            Hosts = [.. hosts.Select(host => new HostReading(AddressesOf(host.Host), host.Reading))],
        };
    }

    private static DeviceReading ReadHost(VSphereItem host, Inventory inventory)
    {
        var vms = inventory.Vms.Where(vm => vm.Text("runtime.host") == host.Id).ToList();
        var stores = inventory.Stores.Where(store => IsReachable(store) && store.All("host", "key").Contains(host.Id));
        var mhz = MhzOf(host);
        return new DeviceReading
        {
            Os = host.Text("summary.config.product.fullName"),
            Model = host.Text("summary.hardware.model"),
            Up = host.Number("summary.quickStats.uptime"),
            Serials =
            [
                .. host.All("summary.hardware.otherIdentifyingInfo", "identifierValue")
                    .Append(host.Text("summary.hardware.uuid") ?? "")
                    .Select(serial => serial.Trim())
                    .Where(serial => serial.Length > 0),
            ],
            StoresName = "Datastores",
            Stores = [.. stores.Select(store => ReadStore(store, inventory.WarnFree))],
            Memory = ReadMemory(host, vms),
            Cpu = mhz == 0 ? null : 100 * (host.Number("summary.quickStats.overallCpuUsage") ?? 0) / mhz,
            Cores = (int?) host.Number("summary.hardware.numCpuCores"),
            Vms = [.. vms.Select(ReadVm)],
        };
    }

    private static MemoryReading? ReadMemory(VSphereItem host, List<VSphereItem> vms)
    {
        if (host.Number("summary.hardware.memorySize") is not { } total)
        {
            return null;
        }
        var used = (host.Number("summary.quickStats.overallMemoryUsage") ?? 0) * Mebibyte;
        var running = vms.Where(IsOn).Sum(vm => vm.Number("summary.quickStats.hostMemoryUsage") ?? 0) * Mebibyte;
        running = Math.Min(used, running);
        return new MemoryReading(total, [new MemoryPart("Virtual machines", running), new MemoryPart("ESXi", used - running)]);
    }

    private static StoreReading ReadStore(VSphereItem store, int warnFree)
    {
        var size = store.Number("summary.capacity") ?? 0;
        var used = size - (store.Number("summary.freeSpace") ?? size);
        return new StoreReading(store.Name, size, used) { Layout = store.Text("summary.type") }.WithLimit(warnFree);
    }

    private static RunningReading ReadVm(VSphereItem vm)
    {
        var isOn = IsOn(vm);
        var most = vm.Number("runtime.maxCpuUsage") ?? 0;
        return new RunningReading(
            vm.Name,
            isOn,
            vm.Number("summary.config.memorySizeMB") * Mebibyte,
            isOn && most > 0 ? 100 * vm.Number("summary.quickStats.overallCpuUsage") / most : null);
    }

    private static List<string> AddressesOf(VSphereItem host) => [host.Name, .. host.All("config.network.vnic", "ipAddress").Distinct()];

    private static double MhzOf(VSphereItem host) =>
        (host.Number("summary.hardware.numCpuCores") ?? 0) * (host.Number("summary.hardware.cpuMhz") ?? 0);

    private static bool IsOn(VSphereItem vm) => vm.Text("runtime.powerState") == "poweredOn";

    private static bool IsReachable(VSphereItem store) => store.Text("summary.accessible") != "false";

    private static bool IsConnected(VSphereItem host) => ConnectionOf(host) == "connected";

    private static string? ConnectionOf(VSphereItem host) => host.Text("runtime.connectionState");

    // --- what counts ---
    private static ProbePart HostsPart(List<VSphereItem> hosts)
    {
        var away = hosts.Find(host => !IsConnected(host));
        var red = hosts.Find(host => host.Text("overallStatus") == "red");
        var yellow = hosts.Find(host => host.Text("overallStatus") == "yellow");
        var connected = $"{hosts.Count(IsConnected)} of {hosts.Count}";

        if (away is not null)
        {
            return Hosts($"{connected} · {away.Name} {ConnectionOf(away)}", "bad");
        }
        if (red is not null)
        {
            return Hosts($"{connected} · {red.Name} has a critical alarm", "bad");
        }
        return yellow is null
            ? Hosts(connected, "ok")
            : Hosts($"{connected} · {yellow.Name} has a warning", "warn");
    }

    private static ProbePart Hosts(string now, string state) => new("hosts", "Hosts connected", now, state);

    private static ProbePart AlarmsPart(List<string> colors)
    {
        var critical = colors.Count(color => color == "red");
        var warning = colors.Count(color => color == "yellow");
        var counts = new List<string>();
        if (critical > 0)
        {
            counts.Add($"{critical} critical");
        }
        if (warning > 0)
        {
            counts.Add($"{warning} warning");
        }

        var now = counts.Count == 0 ? "None" : string.Join(", ", counts);
        var state = (critical, warning) switch
        {
            ( > 0, _) => "bad",
            (_, > 0) => "warn",
            _ => "ok",
        };
        return new ProbePart("alarms", "Triggered alarms", now, state);
    }
}
