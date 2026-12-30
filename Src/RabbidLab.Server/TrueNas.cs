using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>TrueNAS with an API key: pools, disks, memory, CPU, VMs, apps and its snapshot tasks</summary>
public static class TrueNas
{
    private const double Mebibyte = 1024 * 1024;
    private const string LiveNumbers = "reporting.realtime";
    private const string LiveApps = "app.stats";

    public static async Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop)
    {
        var root = SensorKinds.AddressOf(sensor);
        if (IsUnsafe(root))
        {
            return Probe.Down("TrueNAS revokes an API key that is sent over http. Use https://");
        }

        using var device = new DeviceHttp(sensor.Pin, sensor.Trying, TimeSpan.FromSeconds(20));
        var watch = Stopwatch.StartNew();
        try
        {
            await using var api = await TrueNasApi.SignIn(device, root, login.Password, stop);
            if (api is null)
            {
                return device.Failed("Sign-in failed: check the API key");
            }
            return await Read(api, sensor, stop) with
            {
                Ms = (int) watch.ElapsedMilliseconds,
                Pin = device.Offer,
            };
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
        {
            return device.Failed("Sign-in failed: check the API key");
        }
        catch (TrueNasFault fault)
        {
            return device.Failed($"TrueNAS error: {fault.Message}");
        }
        catch (Exception e) when (device.Explain(e) is { } reason)
        {
            return device.Failed(reason);
        }
    }

    private static bool IsUnsafe(string root) =>
        Uri.TryCreate(root, UriKind.Absolute, out var address) && address is { Scheme: "http", IsLoopback: false };

    private static async Task<Probe> Read(TrueNasApi api, Sensor sensor, CancellationToken stop)
    {
        var info = await api.Call("system.info", [], stop);
        var pools = (await api.Call("pool.query", [], stop)).Items().ToList();
        var names = pools.Select(pool => pool.Text("name") ?? "").ToArray();

        var datasets = api.Ask(
            "pool.dataset.query",
            stop,
            new object[] { new object[] { "id", "in", names } },
            new { extra = new { retrieve_children = false } });
        var boot = api.Ask("boot.get_state", stop);
        var disks = api.Ask("disk.query", stop);
        var celsius = api.Ask("disk.temperatures", stop);
        var snapshots = api.Ask("pool.snapshottask.query", stop);
        var replication = api.Ask("replication.query", stop);
        var running = ReadRunning(api, stop);
        var live = await api.Live(LiveNumbers, stop);

        if ((await boot).Text("name") is not null)
        {
            pools.Add(await boot);
        }
        var warnFree = sensor.WarnFree ?? SensorKinds.WarnFree;
        var usable = (await datasets).Items().ToLookup(set => set.Text("id"));
        var stores = pools.Select(pool => ReadPool(pool, usable).WithLimit(warnFree)).ToList();
        var (vms, apps) = await running;
        var memory = ReadMemory(live, vms, apps);

        var version = info.Text("version") ?? "TrueNAS";
        var isNamed = version.StartsWith("TrueNAS", StringComparison.OrdinalIgnoreCase);
        var os = isNamed ? version : $"TrueNAS {version}";
        var reading = new DeviceReading
        {
            Os = os,
            Model = info.Text("system_product"),
            Up = info.Number("uptime_seconds"),
            Serials = [.. new[] { info.Text("system_serial") }.OfType<string>()],
            StoresName = "Pools",
            Stores = stores,
            Memory = memory,
            Cpu = live.Number("cpu", "cpu", "usage"),
            Cores = (int?) info.Number("cores"),
            Disks = ReadDisks((await disks).Items(), await celsius, pools),
            Vms = vms,
            Apps = apps,
            Snapshots = [.. (await snapshots).Items().Select(ReadSnapshots)],
            Replication = [.. (await replication).Items().Select(ReadReplication)],
        };
        return Probe.OfParts(sensor, ReadParts(pools, stores, memory, warnFree), 0) with
        {
            Title = $"Signed in to {os}",
            Detail = $"{info.Text("hostname")} · {PlainText.Count(names.Length, "pool", "pools")} · using the API key",
            Reading = reading,
        };
    }

    // --- what counts ---
    private static List<ProbePart> ReadParts(
        List<JsonElement> pools,
        List<StoreReading> stores,
        MemoryReading? memory,
        int warnFree)
    {
        var parts = new List<ProbePart>();
        if (pools.Count > 0)
        {
            var isSick = stores.Exists(store => store.State != "ok");
            var states = string.Join(" · ", pools.Select(pool => $"{pool.Text("name")} {pool.Text("status")}"));
            parts.Add(new ProbePart("pools", "Pool health", states, isSick ? "bad" : "ok"));
        }

        var disks = pools.SelectMany(DisksOf).ToList();
        if (disks.Count > 0)
        {
            var online = disks.Count(IsOnline);
            parts.Add(new ProbePart("disks", "Disks", $"{online} of {disks.Count} online", online == disks.Count ? "ok" : "bad"));
        }
        if (ProbePart.Space(stores.Select(store => (store.Name, (double?) store.Size, (double?) (store.Size - store.Used))), warnFree) is { } space)
        {
            parts.Add(space);
        }
        if (memory is not null)
        {
            parts.Add(memory.AsPart());
        }
        return parts;
    }

    // --- pools ---
    private static StoreReading ReadPool(JsonElement pool, ILookup<string?, JsonElement> usable)
    {
        var name = pool.Text("name") ?? "pool";
        var size = pool.Number("size") ?? 0;
        var used = size - (pool.Number("free") ?? size);

        // the pool counts parity too, its root dataset has what you can really store
        if (usable[name].FirstOrDefault() is var dataset
            && dataset.Number("used", "parsed") is { } stored
            && dataset.Number("available", "parsed") is { } available)
        {
            size = stored + available;
            used = stored;
        }

        var isSick = !IsOnline(pool) || pool.IsFalse("healthy");
        return new StoreReading(name, size, used)
        {
            State = isSick ? "bad" : "ok",
            Problem = isSick ? DescribeProblem(pool) : null,
            Layout = LayoutOf(pool),
            Scrubbed = pool.Text("scan", "function") == "SCRUB" ? DateOf(pool, "scan", "end_time") : null,
        };
    }

    private static string DescribeProblem(JsonElement pool)
    {
        var problem = IsOnline(pool) ? "Needs attention" : PlainText.Sentence(pool.Text("status") ?? "Unknown");
        var isRebuilding = pool.Text("scan", "function") == "RESILVER" && pool.Text("scan", "state") == "SCANNING";
        return isRebuilding ? $"{problem}, rebuilding {pool.Number("scan", "percentage"):0} %" : problem;
    }

    private static string? LayoutOf(JsonElement pool)
    {
        var vdevs = pool.Items("topology", "data").ToList();
        if (vdevs.Count == 0)
        {
            return null;
        }

        var type = vdevs[0].Text("type") switch
        {
            "DISK" => "Stripe",
            "MIRROR" => "Mirror",
            { } other => other,
            _ => "Unknown",
        };
        return vdevs.Count == 1 || type == "Stripe" ? type : $"{vdevs.Count} x {type}";
    }

    private static bool IsOnline(JsonElement item) => item.Text("status") == "ONLINE";

    // data, cache, log and spare each have their own list
    private static IEnumerable<JsonElement> DisksOf(JsonElement pool)
    {
        if (pool.At("topology") is not { ValueKind: JsonValueKind.Object } topology)
        {
            return [];
        }
        return topology.EnumerateObject().SelectMany(group => DisksIn(group.Value));
    }

    private static IEnumerable<JsonElement> DisksIn(JsonElement vdevs) => vdevs.Items().SelectMany(vdev =>
        vdev.Text("type") == "DISK"
            ? [vdev]
            : vdev.At("children") is { } children ? DisksIn(children) : []);

    // --- disks ---
    private static List<DiskReading> ReadDisks(IEnumerable<JsonElement> disks, JsonElement celsius, List<JsonElement> pools)
    {
        var inPools = pools
            .SelectMany(pool => DisksOf(pool).Select(disk => (Pool: pool.Text("name"), Disk: disk)))
            .ToList();
        var found = new List<DiskReading>();
        foreach (var disk in disks)
        {
            var name = disk.Text("name") ?? "disk";
            var place = inPools.Find(item => item.Disk.Text("disk") == name);
            var isBad = place.Pool is not null && place.Disk.Text("status") is not ("ONLINE" or "AVAIL" or "INUSE");
            found.Add(new DiskReading(name)
            {
                State = isBad ? "bad" : "ok",
                Problem = isBad ? PlainText.Sentence(place.Disk.Text("status") ?? "Failed") : null,
                Celsius = celsius.Number(name),
                Size = disk.Number("size"),
                Model = disk.Text("model"),
                Serial = disk.Text("serial"),
                Store = place.Pool,
            });
        }

        // a dead disk can be gone from the list, the pool still misses it
        found.AddRange(inPools
            .Where(item => !IsOnline(item.Disk) && found.TrueForAll(disk => disk.Name != item.Disk.Text("disk")))
            .Where(item => item.Disk.Text("status") is not ("AVAIL" or "INUSE"))
            .Select(item => new DiskReading(item.Disk.Text("unavail_disk", "name") ?? "Missing")
            {
                State = "bad",
                Problem = PlainText.Sentence(item.Disk.Text("status") ?? "Failed"),
                Serial = item.Disk.Text("unavail_disk", "serial"),
                Store = item.Pool,
            }));
        return found;
    }

    // --- memory, VMs and apps ---
    private static MemoryReading? ReadMemory(JsonElement live, List<RunningReading> vms, List<RunningReading> apps)
    {
        var total = live.Number("memory", "physical_memory_total");
        var available = live.Number("memory", "physical_memory_available");
        if (total is null || available is null)
        {
            return null;
        }

        var cache = live.Number("memory", "arc_size") ?? 0;
        var used = Math.Max(0, total.Value - available.Value - cache);
        var running = Math.Min(used, vms.Concat(apps).Where(item => item.On).Sum(item => item.Memory ?? 0));
        return new MemoryReading(
            total.Value,
            [new MemoryPart("Apps and VMs", running), new MemoryPart("Services", used - running)],
            cache);
    }

    private static async Task<(List<RunningReading> Vms, List<RunningReading> Apps)> ReadRunning(TrueNasApi api, CancellationToken stop)
    {
        var vms = api.Ask("vm.query", stop);
        var apps = (await api.Ask("app.query", stop)).Items().ToList();

        // it only sends something when an app is running
        var usage = apps.Exists(IsRunning) ? await api.Live(LiveApps, stop) : default;
        var used = usage.Items().ToLookup(item => item.Text("app_name"));
        return (
            [
                .. (await vms).Items().Select(vm => new RunningReading(
                    vm.Text("name") ?? "VM",
                    vm.Text("status", "state") == "RUNNING",
                    vm.Number("memory") * Mebibyte)),
            ],
            [
                .. apps.Select(app =>
                {
                    var name = app.Text("name") ?? "app";
                    var now = used[app.Text("id") ?? name].FirstOrDefault();
                    return new RunningReading(name, IsRunning(app), now.Number("memory"), now.Number("cpu_usage"));
                }),
            ]);
    }

    private static bool IsRunning(JsonElement app) => app.Text("state") == "RUNNING";

    // --- its tasks ---
    private static ScheduleReading ReadSnapshots(JsonElement task)
    {
        var unit = task.Text("lifetime_unit")?.ToLowerInvariant() ?? "week";
        var kept = task.Number("lifetime_value") is { } count ? PlainText.Count((int) count, unit, $"{unit}s") : null;
        return ReadTask(task, task.Text("dataset") ?? "dataset") with { Kept = kept };
    }

    private static ScheduleReading ReadReplication(JsonElement task) =>
        ReadTask(task, task.Text("name") ?? "task") with { To = task.Text("target_dataset") };

    private static ScheduleReading ReadTask(JsonElement task, string name)
    {
        var result = task.Text("state", "state");
        return new ScheduleReading(name)
        {
            Last = DateOf(task, "state", "datetime"),
            Result = result is null ? null : PlainText.Sentence(result),
            State = result == "ERROR" ? "bad" : "ok",
        };
    }

    // {"$date": 1766900000000}
    private static DateTime? DateOf(JsonElement element, params string[] path) =>
        element.Number([.. path, "$date"]) is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds((long) ms).UtcDateTime : null;
}
