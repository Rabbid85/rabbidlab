using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>a UniFi console over its official API, with an API key: the gateway, access points, switches and clients</summary>
public static class UniFi
{
    public static readonly string[] Parts = ["devices", "memory"];

    private const int PageSize = 200;
    private const int MostPages = 20;

    public static async Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop)
    {
        using var device = new DeviceHttp(sensor.Pin, sensor.Trying, TimeSpan.FromSeconds(20));
        device.Http.DefaultRequestHeaders.Add("X-API-Key", login.Password);
        var api = SensorKinds.AddressOf(sensor) + "/proxy/network/integration/v1";
        var watch = Stopwatch.StartNew();
        try
        {
            return await Read(device, api, sensor, stop) with
            {
                Ms = (int) watch.ElapsedMilliseconds,
                Pin = device.Offer,
            };
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return device.Failed("Sign-in failed: check the API key");
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return device.Failed("The UniFi API was not found. It needs UniFi Network 9 or later");
        }
        catch (Exception e) when (device.Explain(e) is { } reason)
        {
            return device.Failed(reason);
        }
    }

    private static async Task<Probe> Read(DeviceHttp device, string api, Sensor sensor, CancellationToken stop)
    {
        var info = await device.Get($"{api}/info", stop);
        var sites = await ReadAll(device, $"{api}/sites", stop);
        if (sites.Count == 0)
        {
            return device.Failed("No UniFi site found");
        }

        var devices = new List<JsonElement>();
        var clients = new List<JsonElement>();
        var gateway = default(JsonElement);
        var numbers = default(JsonElement);
        foreach (var id in sites.Select(site => site.Text("id")).OfType<string>())
        {
            var found = await ReadAll(device, $"{api}/sites/{id}/devices", stop);
            devices.AddRange(found);
            clients.AddRange(await ReadAll(device, $"{api}/sites/{id}/clients", stop));
            if (gateway.ValueKind == JsonValueKind.Undefined && found.Find(IsGateway) is { ValueKind: JsonValueKind.Object } first)
            {
                gateway = first;
                numbers = await device.Get($"{api}/sites/{id}/devices/{first.Text("id")}/statistics/latest", stop);
            }
        }

        var memory = numbers.Number("memoryUtilizationPct") is { } percent
            ? new MemoryReading(100, [new MemoryPart("In use", percent)]) { IsPercent = true }
            : null;
        List<ProbePart> parts = [DevicesPart(devices)];
        if (memory is not null)
        {
            parts.Add(memory.AsPart());
        }

        var version = $"UniFi Network {info.Text("applicationVersion")}".Trim();
        return Probe.OfParts(sensor, parts, 0) with
        {
            Title = $"Signed in to {version}",
            Detail = $"{Counted(devices, "device")} · {Counted(clients, "client")} · using the API key",
            Reading = new DeviceReading
            {
                Os = version,
                Model = gateway.Text("model"),
                Up = numbers.Number("uptimeSec"),
                Memory = memory,
                Cpu = numbers.Number("cpuUtilizationPct"),
                Internet = numbers.Number("uplink", "rxRateBps") is { } down
                    ? new TrafficReading(down, numbers.Number("uplink", "txRateBps") ?? 0)
                    : null,
                FactsName = "Network",
                Facts = [.. ReadFacts(devices, clients)],
            },
        };
    }

    private static string Counted(List<JsonElement> items, string word) => PlainText.Count(items.Count, word, $"{word}s");

    private static IEnumerable<Fact> ReadFacts(List<JsonElement> devices, List<JsonElement> clients)
    {
        var wireless = clients.Count(client => client.Text("type") == "WIRELESS");
        yield return new Fact("Clients", $"{clients.Count}, {wireless} on Wi-Fi");

        var accessPoints = devices.Where(device => HasFeature(device, "accessPoint")).ToList();
        if (accessPoints.Count > 0)
        {
            yield return new Fact("Access points", Online(accessPoints));
        }
        var switches = devices.Where(device => HasFeature(device, "switching") && !IsGateway(device)).ToList();
        if (switches.Count > 0)
        {
            yield return new Fact("Switches", Online(switches));
        }
        var updates = devices.Count(device => device.At("firmwareUpdatable") is { ValueKind: JsonValueKind.True });
        yield return new Fact("Updates", updates == 0 ? "None" : PlainText.Count(updates, "device", "devices"));
    }

    private static ProbePart DevicesPart(List<JsonElement> devices)
    {
        var away = devices.Find(device => !IsOnline(device));
        var now = $"{devices.Count(IsOnline)} of {devices.Count} online";
        return away.ValueKind == JsonValueKind.Undefined
            ? new ProbePart("devices", "Devices", now, "ok")
            : new ProbePart("devices", "Devices", $"{now} · {away.Text("name")} is offline", "bad");
    }

    private static string Online(List<JsonElement> devices) => $"{devices.Count(IsOnline)} of {devices.Count} online";

    // busy updating or being adopted is not a problem
    private static bool IsOnline(JsonElement device) =>
        device.Text("state") is not ("OFFLINE" or "CONNECTION_INTERRUPTED" or "ISOLATED");

    private static bool HasFeature(JsonElement device, string feature) =>
        device.Items("features").Any(item => item.GetString() == feature);

    // the API doesn't say which one is the gateway, but their models all start the same way
    private static bool IsGateway(JsonElement device)
    {
        var model = (device.Text("model") ?? "").Replace("UniFi ", "", StringComparison.OrdinalIgnoreCase);
        string[] gateways = ["UDM", "UDR", "UDW", "UCG", "UXG", "USG", "UX", "EFG", "Dream", "Cloud Gateway", "Express", "Gateway"];
        return gateways.Any(name => model.StartsWith(name, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<List<JsonElement>> ReadAll(DeviceHttp device, string url, CancellationToken stop)
    {
        var found = new List<JsonElement>();
        for (var page = 0; page < MostPages; page++)
        {
            var answer = await device.Get($"{url}?offset={found.Count}&limit={PageSize}", stop);
            var before = found.Count;
            found.AddRange(answer.Items("data"));
            if (found.Count == before || found.Count >= (answer.Number("totalCount") ?? 0))
            {
                break;
            }
        }
        return found;
    }
}
