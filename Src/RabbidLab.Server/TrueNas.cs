using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>TrueNAS over its REST API, with an API key</summary>
public static class TrueNas
{
    public static async Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop)
    {
        using var device = new DeviceHttp(sensor.Pin, sensor.Trying, TimeSpan.FromSeconds(20));
        device.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Password);
        var api = SensorKinds.AddressOf(sensor) + "/api/v2.0";
        var watch = Stopwatch.StartNew();
        try
        {
            var info = await device.Get($"{api}/system/info", stop);
            var pools = (await device.Get($"{api}/pool", stop)).Items().ToList();
            var parts = ReadParts(pools, sensor.WarnFree ?? SensorKinds.WarnFree);

            var version = info.Text("version") ?? "TrueNAS";
            var isNamed = version.StartsWith("TrueNAS", StringComparison.OrdinalIgnoreCase);
            return Probe.OfParts(sensor, parts, (int) watch.ElapsedMilliseconds) with
            {
                Title = $"Signed in to {(isNamed ? version : $"TrueNAS {version}")}",
                Detail = $"{info.Text("hostname")} · {PlainText.Count(pools.Count, "pool", "pools")} · using the API key",
                Pin = device.Offer,
            };
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
        {
            return device.Failed("Sign-in failed: check the API key");
        }
        catch (Exception e) when (device.Explain(e) is { } reason)
        {
            return device.Failed(reason);
        }
    }

    private static List<ProbePart> ReadParts(List<JsonElement> pools, int warnFree)
    {
        var parts = new List<ProbePart>();
        if (pools.Count == 0)
        {
            return parts;
        }

        var isSick = pools.Any(pool => pool.Text("status") != "ONLINE" || pool.IsFalse("healthy"));
        var states = string.Join(" · ", pools.Select(pool => $"{pool.Text("name")} {pool.Text("status")}"));
        parts.Add(new ProbePart("pools", "Pool health", states, isSick ? "bad" : "ok"));

        var disks = pools.SelectMany(DiskStates).ToList();
        if (disks.Count > 0)
        {
            var online = disks.Count(state => state == "ONLINE");
            parts.Add(new ProbePart("disks", "Disks", $"{online} of {disks.Count} online", online == disks.Count ? "ok" : "bad"));
        }

        var spaces = pools.Select(pool => (pool.Text("name") ?? "pool", pool.Number("size"), pool.Number("free")));
        if (ProbePart.Space(spaces, warnFree) is { } space)
        {
            parts.Add(space);
        }
        return parts;
    }

    // data, cache, log and spare each have their own list
    private static IEnumerable<string> DiskStates(JsonElement pool)
    {
        if (pool.At("topology") is not { ValueKind: JsonValueKind.Object } topology)
        {
            return [];
        }
        return topology.EnumerateObject().SelectMany(group => DisksIn(group.Value));
    }

    private static IEnumerable<string> DisksIn(JsonElement vdevs) => vdevs.Items().SelectMany(vdev =>
        vdev.Text("type") == "DISK"
            ? [vdev.Text("status") ?? "UNKNOWN"]
            : vdev.At("children") is { } children ? DisksIn(children) : []);
}
