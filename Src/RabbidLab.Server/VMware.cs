using System.Diagnostics;
using System.Globalization;

namespace RabbidLab.Server;

/// <summary>vCenter or a single ESXi host. A read-only user is enough</summary>
public static class VMware
{
    public static readonly string[] Parts = ["hosts", "space", "alarms"];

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
                return await Read(vsphere, sensor, login, stop) with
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

    private static async Task<Probe> Read(VSphere vsphere, Sensor sensor, Login login, CancellationToken stop)
    {
        var hosts = await vsphere.List("HostSystem", ["name", "runtime.connectionState", "overallStatus"], stop);
        var stores = await vsphere.List("Datastore", ["name", "summary.capacity", "summary.freeSpace", "summary.accessible"], stop);
        var alarms = await vsphere.AlarmColors(stop);

        var parts = new List<ProbePart>();
        if (hosts.Count > 0)
        {
            parts.Add(HostsPart(hosts));
        }

        var spaces = stores
            .Where(store => store.GetValueOrDefault("summary.accessible") != "false")
            .Select(store => (NameOf(store), Number(store, "summary.capacity"), Number(store, "summary.freeSpace")));
        if (ProbePart.Space(spaces, sensor.WarnFree ?? SensorKinds.WarnFree) is { } space)
        {
            parts.Add(space with { Name = "Datastore free space" });
        }
        parts.Add(AlarmsPart(alarms));

        var counts = $"{PlainText.Count(hosts.Count, "host", "hosts")} · {PlainText.Count(stores.Count, "datastore", "datastores")}";
        return Probe.OfParts(sensor, parts, 0) with
        {
            Title = $"Signed in to {vsphere.Product}",
            Detail = $"{counts} · as {login.Username}",
        };
    }

    private static ProbePart HostsPart(List<Dictionary<string, string>> hosts)
    {
        var away = hosts.Find(host => ConnectionOf(host) != "connected");
        var red = hosts.Find(host => host.GetValueOrDefault("overallStatus") == "red");
        var yellow = hosts.Find(host => host.GetValueOrDefault("overallStatus") == "yellow");
        var connected = $"{hosts.Count(host => ConnectionOf(host) == "connected")} of {hosts.Count}";

        if (away is not null)
        {
            return Hosts($"{connected} · {NameOf(away)} {ConnectionOf(away)}", "bad");
        }
        if (red is not null)
        {
            return Hosts($"{connected} · {NameOf(red)} has a critical alarm", "bad");
        }
        return yellow is null
            ? Hosts(connected, "ok")
            : Hosts($"{connected} · {NameOf(yellow)} has a warning", "warn");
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

    private static string NameOf(Dictionary<string, string> item) => item.GetValueOrDefault("name") ?? "Unnamed";

    private static string? ConnectionOf(Dictionary<string, string> host) => host.GetValueOrDefault("runtime.connectionState");

    private static double? Number(Dictionary<string, string> item, string name) =>
        double.TryParse(item.GetValueOrDefault(name), CultureInfo.InvariantCulture, out var number) ? number : null;
}
