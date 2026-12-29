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

                var volumes = storage.Items("data", "volumes").ToList();
                var disks = storage.Items("data", "disks").ToList();
                var parts = ReadParts(volumes, disks, sensor.WarnFree ?? SensorKinds.WarnFree);
                var system = info.Text("data", "version_string") ?? "DSM";
                var model = info.Text("data", "model") ?? "Synology";
                var counts = $"{PlainText.Count(volumes.Count, "volume", "volumes")} · {PlainText.Count(disks.Count, "disk", "disks")}";
                return Probe.OfParts(sensor, parts, (int) watch.ElapsedMilliseconds) with
                {
                    Title = $"Signed in to {system} on a {model}",
                    Detail = $"{counts} · as {login.Username}",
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
