using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>server hardware over Redfish: iDRAC, iLO, Supermicro. A read-only user is enough</summary>
public static class Redfish
{
    public static readonly string[] Parts = ["health", "power", "fans", "temps", "disks"];
    private const int MostDisks = 64;

    public static async Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop)
    {
        using var device = new DeviceHttp(sensor.Pin, sensor.Trying, TimeSpan.FromSeconds(30));
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{login.Username}:{login.Password}"));
        device.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", basic);
        var server = new Server(device, SensorKinds.AddressOf(sensor), stop);
        try
        {
            return await Read(server, sensor, login);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return device.Failed("Redfish not found. Check that this is an iDRAC, iLO or BMC address");
        }
        catch (Exception e) when (device.Explain(e) is { } reason)
        {
            return device.Failed(reason);
        }
    }

    private static async Task<Probe> Read(Server server, Sensor sensor, Login login)
    {
        var watch = Stopwatch.StartNew();
        if ((await server.Get("/redfish/v1/Systems")).Members().FirstOrDefault() is not { } systemPath)
        {
            return server.Device.Failed("No system found in Redfish");
        }

        var system = await server.Get(systemPath);
        var chassis = await ReadChassis(server, system);
        var power = Quietly(() => ReadPower(server, chassis), new Power([], null));
        var thermal = Quietly(() => ReadThermal(server, chassis), default);
        var drives = Quietly(() => ReadDrives(server, system), []);
        var manager = await ReadManager(server, system);
        var fans = Count((await thermal).Items("Fans"));
        var supplies = Count((await power).Supplies);
        var temperatures = (await thermal).Items("Temperatures")
            .Where(sensor => IsPresent(sensor) && Celsius(sensor) is not null)
            .ToList();

        var parts = new List<ProbePart>();
        if ((system.Text("Status", "HealthRollup") ?? system.Text("Status", "Health")) is { } health)
        {
            parts.Add(new ProbePart("health", "Overall health", health, StateOf(health)));
        }
        parts.AddRange(CountPart("power", "Power supplies", supplies));
        parts.AddRange(CountPart("fans", "Fans", fans));
        if (temperatures.Count > 0)
        {
            var worst = temperatures.Select(HealthOf).MaxBy(Rank)!;
            parts.Add(new ProbePart("temps", "Temperature", DescribeHeat(temperatures), worst));
        }
        parts.AddRange(CountPart("disks", "Disks", Count(await drives)));

        return Probe.OfParts(sensor, parts, (int) watch.ElapsedMilliseconds) with
        {
            Title = $"Signed in to {ControllerName(system, manager)} on a {system.Text("Model") ?? "server"}",
            Detail = string.Join(" · ", Facts(system, manager).Append($"as {login.Username}")),
            Pin = server.Device.Offer,
            Reading = new DeviceReading
            {
                Os = IsDell(system) ? "iDRAC" : manager.Text("Model"),
                Model = system.Text("Model"),
                // only dell puts the service tag in SKU, for the rest it is a product number
                Serials =
                [
                    .. new[] { IsDell(system) ? system.Text("SKU") : null, system.Text("SerialNumber"), system.Text("UUID") }
                        .OfType<string>(),
                ],
                Disks = [.. (await drives).Select(ReadDisk)],
                Hardware = new HardwareReading
                {
                    Watts = (await power).Watts,
                    Inlet = Named(temperatures, "Inlet") is { } inlet ? Celsius(inlet) : null,
                    Fans = fans?.AsCount(),
                    Supplies = supplies?.AsCount(),
                },
            },
        };
    }

    private static async Task<JsonElement> ReadChassis(Server server, JsonElement system)
    {
        var path = system.FirstLink("Links", "Chassis") ?? (await server.Get("/redfish/v1/Chassis")).Members().FirstOrDefault();
        return path is null ? default : await server.Get(path);
    }

    private static async Task<JsonElement> ReadManager(Server server, JsonElement system)
    {
        if (system.FirstLink("Links", "ManagedBy") is not { } path)
        {
            return default;
        }
        return await Quietly(() => server.Get(path), default);
    }

    private static bool IsDell(JsonElement system) =>
        system.Text("Manufacturer")?.StartsWith("Dell", StringComparison.OrdinalIgnoreCase) == true;

    private static string ControllerName(JsonElement system, JsonElement manager)
    {
        if (manager.Text("Model") is { } model && model.Contains("iLO", StringComparison.OrdinalIgnoreCase))
        {
            return model;
        }
        return IsDell(system) ? "the iDRAC" : "the BMC";
    }

    private static IEnumerable<string> Facts(JsonElement system, JsonElement manager)
    {
        // dell keeps the service tag in SKU
        if (IsDell(system) && system.Text("SKU") is { } tag)
        {
            yield return $"Service tag {tag}";
        }
        if (!IsDell(system) && system.Text("SerialNumber") is { } serial)
        {
            yield return $"Serial {serial}";
        }
        if (manager.Text("FirmwareVersion") is { } firmware)
        {
            yield return $"firmware {firmware}";
        }
    }

    private static async Task<Power> ReadPower(Server server, JsonElement chassis)
    {
        if (chassis.Link("Power") is { } path)
        {
            var power = await server.Get(path);
            var watts = power.Items("PowerControl").Select(control => control.Number("PowerConsumedWatts")).FirstOrDefault();
            return new Power([.. power.Items("PowerSupplies")], watts);
        }

        // newer servers moved it
        if (chassis.Link("PowerSubsystem") is { } subsystem && (await server.Get(subsystem)).Link("PowerSupplies") is { } list)
        {
            var supplies = await server.GetAll((await server.Get(list)).Members());
            var metrics = chassis.Link("EnvironmentMetrics") is { } link ? await Quietly(() => server.Get(link), default) : default;
            return new Power(supplies, metrics.Number("PowerWatts", "Reading"));
        }
        return new Power([], null);
    }

    private static async Task<JsonElement> ReadThermal(Server server, JsonElement chassis) =>
        chassis.Link("Thermal") is { } path ? await server.Get(path) : default;

    private static string DescribeHeat(List<JsonElement> sensors)
    {
        var inlet = Named(sensors, "Inlet");
        var exhaust = Named(sensors, "Exhaust");
        if (inlet is null)
        {
            var hottest = sensors.MaxBy(Celsius);
            return $"Highest {Celsius(hottest):0} °C ({hottest.Text("Name")})";
        }
        return exhaust is null
            ? $"Inlet {Celsius(inlet.Value):0} °C"
            : $"Inlet {Celsius(inlet.Value):0} °C · exhaust {Celsius(exhaust.Value):0} °C";
    }

    private static JsonElement? Named(List<JsonElement> sensors, string word)
    {
        var at = sensors.FindIndex(sensor => sensor.Text("Name")?.Contains(word, StringComparison.OrdinalIgnoreCase) == true);
        return at < 0 ? null : sensors[at];
    }

    private static double? Celsius(JsonElement sensor) => sensor.Number("ReadingCelsius");

    private static async Task<List<JsonElement>> ReadDrives(Server server, JsonElement system)
    {
        if (system.Link("Storage") is not { } path)
        {
            return [];
        }
        var controllers = await server.GetAll((await server.Get(path)).Members());
        var drives = controllers.SelectMany(controller => controller.Items("Drives")).Select(PathOf).OfType<string>();
        return [.. (await server.GetAll(drives.Take(MostDisks))).Where(IsPresent)];
    }

    private static DiskReading ReadDisk(JsonElement drive)
    {
        var state = HealthOf(drive);
        var bay = drive.Number("PhysicalLocation", "PartLocation", "LocationOrdinalValue");
        return new DiskReading(bay is null ? drive.Text("Name") ?? "Disk" : $"{bay}")
        {
            State = drive.At("FailurePredicted") is { ValueKind: JsonValueKind.True } && state == "ok" ? "warn" : state,
            Problem = state == "ok" ? null : drive.Text("Status", "Health"),
            Size = drive.Number("CapacityBytes"),
            Model = drive.Text("Model"),
            Serial = drive.Text("SerialNumber"),
        };
    }

    // null when it has none
    private static Tally? Count(IEnumerable<JsonElement> items)
    {
        var present = items.Where(IsPresent).ToList();
        if (present.Count == 0)
        {
            return null;
        }
        var worst = present.MaxBy(item => Rank(HealthOf(item)));
        return new Tally(present.Count(item => HealthOf(item) == "ok"), present.Count, worst);
    }

    // such as 1 of 2 OK · PS2 Critical
    private static IEnumerable<ProbePart> CountPart(string key, string name, Tally? tally)
    {
        if (tally is null)
        {
            yield break;
        }

        var note = $"{tally.Ok} of {tally.All} OK";
        if (HealthOf(tally.Worst) != "ok")
        {
            var worstName = tally.Worst.Text("Name") ?? tally.Worst.Text("MemberId") ?? "one";
            note += $" · {worstName} {tally.Worst.Text("Status", "Health")}";
        }
        yield return new ProbePart(key, name, note, HealthOf(tally.Worst));
    }

    private sealed record Power(IReadOnlyList<JsonElement> Supplies, double? Watts);

    private sealed record Tally(int Ok, int All, JsonElement Worst)
    {
        public OkCount AsCount() => new(Ok, All) { State = HealthOf(Worst) };
    }

    // empty bays are listed too
    private static bool IsPresent(JsonElement item) =>
        item.Text("Status", "State") is not ("Absent" or "Disabled" or "UnavailableOffline");

    private static string HealthOf(JsonElement item) => StateOf(item.Text("Status", "Health"));

    private static string StateOf(string? health) => health switch
    {
        "Critical" => "bad",
        "Warning" => "warn",
        _ => "ok",
    };

    private static int Rank(string state) => state switch
    {
        "bad" => 2,
        "warn" => 1,
        _ => 0,
    };

    // every maker leaves something out, show the parts we did get
    private static async Task<T> Quietly<T>(Func<Task<T>> read, T missing)
    {
        try
        {
            return await read();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            return missing;
        }
    }

    private static string? PathOf(JsonElement item) => item.Text("@odata.id");

    private static string? Link(this JsonElement element, string name) => element.Text(name, "@odata.id");

    private static string? FirstLink(this JsonElement element, params string[] path) =>
        element.Items(path).Select(PathOf).OfType<string>().FirstOrDefault();

    private static IEnumerable<string> Members(this JsonElement collection) =>
        collection.Items("Members").Select(PathOf).OfType<string>();

    private sealed record Server(DeviceHttp Device, string Root, CancellationToken Stop)
    {
        public Task<JsonElement> Get(string path) => Device.Get(Root + path, Stop);

        // a BMC falls over when you ask it for everything at once
        public async Task<JsonElement[]> GetAll(IEnumerable<string> paths)
        {
            using var slots = new SemaphoreSlim(6);
            return await Task.WhenAll(paths.Select(async path =>
            {
                await slots.WaitAsync(Stop);
                try
                {
                    return await Get(path);
                }
                finally
                {
                    slots.Release();
                }
            }));
        }
    }
}
