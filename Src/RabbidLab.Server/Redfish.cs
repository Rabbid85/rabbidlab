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
        var reads = await Task.WhenAll(
            Quietly(() => ReadPower(server, chassis)),
            Quietly(() => ReadThermal(server, chassis)),
            Quietly(() => ReadDisks(server, system)));
        var manager = await ReadManager(server, system);

        var parts = new List<ProbePart>();
        if ((system.Text("Status", "HealthRollup") ?? system.Text("Status", "Health")) is { } health)
        {
            parts.Add(new ProbePart("health", "Overall health", health, StateOf(health)));
        }
        parts.AddRange(reads.SelectMany(read => read));

        return Probe.OfParts(sensor, parts, (int) watch.ElapsedMilliseconds) with
        {
            Title = $"Signed in to {ControllerName(system, manager)} on a {system.Text("Model") ?? "server"}",
            Detail = string.Join(" · ", Facts(system, manager).Append($"as {login.Username}")),
            Pin = server.Device.Offer,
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
        var found = await Quietly<JsonElement>(async () => [await server.Get(path)]);
        return found.FirstOrDefault();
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

    private static async Task<List<ProbePart>> ReadPower(Server server, JsonElement chassis)
    {
        if (chassis.Link("Power") is { } power)
        {
            return Count("power", "Power supplies", (await server.Get(power)).Items("PowerSupplies"));
        }

        // newer servers moved it
        if (chassis.Link("PowerSubsystem") is { } subsystem && (await server.Get(subsystem)).Link("PowerSupplies") is { } list)
        {
            var paths = (await server.Get(list)).Members();
            return Count("power", "Power supplies", await server.GetAll(paths));
        }
        return [];
    }

    private static async Task<List<ProbePart>> ReadThermal(Server server, JsonElement chassis)
    {
        if (chassis.Link("Thermal") is not { } path)
        {
            return [];
        }

        var thermal = await server.Get(path);
        var parts = Count("fans", "Fans", thermal.Items("Fans"));
        var sensors = thermal.Items("Temperatures")
            .Where(sensor => IsPresent(sensor) && Celsius(sensor) is not null)
            .ToList();
        if (sensors.Count > 0)
        {
            var worst = sensors.Select(HealthOf).MaxBy(Rank)!;
            parts.Add(new ProbePart("temps", "Temperature", DescribeHeat(sensors), worst));
        }
        return parts;
    }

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

    private static async Task<List<ProbePart>> ReadDisks(Server server, JsonElement system)
    {
        if (system.Link("Storage") is not { } path)
        {
            return [];
        }
        var controllers = await server.GetAll((await server.Get(path)).Members());
        var disks = controllers.SelectMany(controller => controller.Items("Drives")).Select(PathOf).OfType<string>();
        return Count("disks", "Disks", await server.GetAll(disks.Take(MostDisks)));
    }

    // such as 1 of 2 OK · PS2 Critical
    private static List<ProbePart> Count(string key, string name, IEnumerable<JsonElement> items)
    {
        var present = items.Where(IsPresent).ToList();
        if (present.Count == 0)
        {
            return [];
        }

        var ok = present.Count(item => HealthOf(item) == "ok");
        var worst = present.MaxBy(item => Rank(HealthOf(item)));
        var note = $"{ok} of {present.Count} OK";
        if (HealthOf(worst) != "ok")
        {
            var worstName = worst.Text("Name") ?? worst.Text("MemberId") ?? "one";
            note += $" · {worstName} {worst.Text("Status", "Health")}";
        }
        return [new ProbePart(key, name, note, HealthOf(worst))];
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
    private static async Task<List<T>> Quietly<T>(Func<Task<List<T>>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            return [];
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
