using System.Diagnostics;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>Synology DSM over its web API. The account has to be an administrator or DSM won't say much</summary>
public static class Synology
{
    public static async Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop)
    {
        using var device = new DeviceHttp(sensor.Pin, sensor.Trying, TimeSpan.FromSeconds(20));
        var api = SensorKinds.AddressOf(sensor) + "/webapi";
        var watch = Stopwatch.StartNew();
        try
        {
            var answer = await SignIn(device, api, login, stop);
            if (answer.Text("data", "sid") is not { } session)
            {
                return device.Failed(WhyRefused(answer.Number("error", "code")));
            }

            var sid = Uri.EscapeDataString(session);
            try
            {
                var info = await device.Get($"{api}/entry.cgi?api=SYNO.DSM.Info&version=2&method=getinfo&_sid={sid}", stop);
                var storage = await device.Get($"{api}/entry.cgi?api=SYNO.Storage.CGI.Storage&version=1&method=load_info&_sid={sid}", stop);
                if (storage.IsFalse("success"))
                {
                    return device.Failed("DSM did not return storage details. The account must be in the administrators group");
                }
                var usage = await ReadUsage(device, api, sid, stop);
                return Read(sensor, info, storage, usage) with
                {
                    Ms = (int) watch.ElapsedMilliseconds,
                    Detail = $"{CountOf(storage)} · as {login.Username}",
                    Pin = device.Offer,
                };
            }
            finally
            {
                // or DSM keeps a session for every check
                var signOut = $"{api}/auth.cgi?api=SYNO.API.Auth&version=6&method=logout&session=RabbidLab&_sid={sid}";
                await DeviceHttp.SignOut(async () => (await device.Http.GetAsync(signOut, CancellationToken.None)).Dispose());
            }
        }
        catch (Exception e) when (device.Explain(e) is { } reason)
        {
            return device.Failed(reason);
        }
    }

    private static Task<JsonElement> SignIn(DeviceHttp device, string api, Login login, CancellationToken stop) =>
        device.Post($"{api}/auth.cgi", new Dictionary<string, string>
        {
            ["api"] = "SYNO.API.Auth",
            ["version"] = "6",
            ["method"] = "login",
            ["account"] = login.Username ?? "",
            ["passwd"] = login.Password,
            ["session"] = "RabbidLab",
            ["format"] = "sid",
        }, stop);

    // some models don't have it, the rest is still worth showing
    private static async Task<JsonElement> ReadUsage(DeviceHttp device, string api, string sid, CancellationToken stop)
    {
        try
        {
            return await device.Get($"{api}/entry.cgi?api=SYNO.Core.System.Utilization&version=1&method=get&_sid={sid}", stop);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            return default;
        }
    }

    private static string CountOf(JsonElement storage)
    {
        var volumes = storage.Items("data", "volumes").Count();
        var disks = storage.Items("data", "disks").Count();
        return $"{PlainText.Count(volumes, "volume", "volumes")} · {PlainText.Count(disks, "disk", "disks")}";
    }

    private static Probe Read(Sensor sensor, JsonElement info, JsonElement storage, JsonElement usage)
    {
        var warnFree = sensor.WarnFree ?? SensorKinds.WarnFree;
        var volumes = storage.Items("data", "volumes").ToList();
        var disks = storage.Items("data", "disks").ToList();
        var memory = ReadMemory(usage);
        var parts = ReadParts(volumes, disks, warnFree);
        if (memory is not null)
        {
            parts.Add(memory.AsPart());
        }

        var system = info.Text("data", "version_string") ?? "DSM";
        var model = info.Text("data", "model") ?? "Synology";
        return Probe.OfParts(sensor, parts, 0) with
        {
            Title = $"Signed in to {system} on a {model}",
            Reading = new DeviceReading
            {
                Os = system,
                Model = model,
                Up = info.Number("data", "uptime"),
                StoresName = "Volumes",
                Stores = [.. volumes.Select(volume => ReadVolume(volume).WithLimit(warnFree))],
                Memory = memory,
                Cpu = usage.Number("data", "cpu", "user_load") + usage.Number("data", "cpu", "system_load"),
                Disks = [.. disks.Select(ReadDisk)],
            },
        };
    }

    private static MemoryReading? ReadMemory(JsonElement usage)
    {
        const double kilobyte = 1024;
        var total = usage.Number("data", "memory", "total_real") * kilobyte;
        var used = usage.Number("data", "memory", "real_usage") / 100 * total;
        return total is null || used is null ? null : new MemoryReading(total.Value, [new MemoryPart("In use", used.Value)]);
    }

    private static StoreReading ReadVolume(JsonElement volume)
    {
        var status = volume.Text("status") ?? "unknown";
        return new StoreReading(NameOf(volume), volume.Number("size", "total") ?? 0, volume.Number("size", "used") ?? 0)
        {
            State = status == "normal" ? "ok" : "bad",
            Problem = status == "normal" ? null : PlainText.Sentence(status),
            Layout = volume.Text("device_type") is { } type ? PlainText.Sentence(type) : null,
        };
    }

    private static DiskReading ReadDisk(JsonElement disk) => new(disk.Text("name") ?? disk.Text("id") ?? "Disk")
    {
        State = IsNormal(disk) ? "ok" : "bad",
        Problem = IsNormal(disk) ? null : PlainText.Sentence(disk.Text("status") ?? "failed"),
        Celsius = disk.Number("temp"),
        Size = disk.Number("size_total"),
        Model = disk.Text("model")?.Trim(),
        Serial = disk.Text("serial"),
    };

    private static string WhyRefused(double? code) => code switch
    {
        400 or 401 => "Sign-in failed: check the username and password",
        402 => "The account is not allowed to use DSM",
        403 or 404 or 406 => "The account has 2-step verification enabled. Use an account without it.",
        407 => "DSM has blocked this server's IP address",
        _ => $"DSM refused the sign-in (error {code})",
    };

    private static List<ProbePart> ReadParts(List<JsonElement> volumes, List<JsonElement> disks, int warnFree)
    {
        var parts = new List<ProbePart>();
        if (volumes.Count > 0)
        {
            var isSick = volumes.Any(volume => volume.Text("status") != "normal");
            var states = string.Join(" · ", volumes.Select(volume => $"{NameOf(volume)} {volume.Text("status")}"));
            parts.Add(new ProbePart("pools", "Volume health", states, isSick ? "bad" : "ok"));
        }
        if (disks.Count > 0)
        {
            var normal = disks.Count(IsNormal);
            parts.Add(new ProbePart("disks", "Disks", $"{normal} of {disks.Count} normal", normal == disks.Count ? "ok" : "bad"));
        }
        if (ProbePart.Space(volumes.Select(SpaceOn), warnFree) is { } space)
        {
            parts.Add(space);
        }
        return parts;
    }

    private static string NameOf(JsonElement volume) => volume.Text("display_name") ?? volume.Text("id") ?? "volume";

    private static bool IsNormal(JsonElement disk) =>
        disk.Text("status") is "normal" or "initialized" && disk.Text("smart_status") is null or "normal" or "safe";

    private static (string Name, double? Size, double? Free) SpaceOn(JsonElement volume)
    {
        var total = volume.Number("size", "total");
        return (NameOf(volume), total, total - volume.Number("size", "used"));
    }
}
