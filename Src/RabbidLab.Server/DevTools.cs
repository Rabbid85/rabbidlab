using System.Text;

namespace RabbidLab.Server;

/// <summary>Dev only. up-07.rabbidlab.test acts like a site that answers, down-03.rabbidlab.test like one that doesn't</summary>
public static class DevTools
{
    /// <summary>what you add with a test address is gone after this</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromSeconds(30);

    private const string Domain = ".rabbidlab.test";

    private static readonly string[] Colors =
    [
        "#FF6A45",
        "#FF8A3D",
        "#F2BE6B",
        "#5FD4A0",
        "#3CC7C7",
        "#6FA8FF",
        "#7C83FF",
        "#B07CE8",
        "#F06BB4",
    ];

    public static bool On(SettingsStore settings) => Product.Dev && settings.Current.DevTools;

    public static bool IsTest(string? target) => HostOf(target).EndsWith(Domain, StringComparison.OrdinalIgnoreCase);

    public static bool IsDown(string? target) => HostOf(target).StartsWith("down", StringComparison.OrdinalIgnoreCase);

    private static string HostOf(string? target)
    {
        var text = target?.Trim() ?? "";
        var url = text.Contains("://", StringComparison.Ordinal) ? text : $"http://{text}";
        return Uri.TryCreate(url, UriKind.Absolute, out var address) ? address.Host : "";
    }

    private static int NumberOf(string target)
    {
        var digits = HostOf(target).Split('.')[0].Where(char.IsDigit);
        return int.TryParse(string.Concat(digits), out var number) ? number : 1;
    }

    /// <summary>takes a second, so you get to see it load</summary>
    public static async Task<LinkLook> Look(string url, CancellationToken stop)
    {
        await Task.Delay(Random.Shared.Next(700, 1600), stop);
        var number = NumberOf(url);
        var host = HostOf(url);
        var ip = $"192.0.2.{number % 250 + 2}";
        return IsDown(url)
            ? new LinkLook(host.Split('.')[0], null, ip, null, $"{host} did not respond. Enter the details manually.")
            : new LinkLook($"Test {number:00}", "Test site from Developer tools", ip, Icon(number), null, "the test site");
    }

    public static async Task<Probe> Check(Sensor sensor, CancellationToken stop)
    {
        if (sensor.Trying)
        {
            await Task.Delay(700, stop);
        }
        return IsDown(sensor.Target)
            ? new Probe(false, Note: "No response (test)")
            : new Probe(true, 3 + Random.Shared.Next(40), "Responding (test)");
    }

    private static string Icon(int number)
    {
        var svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32">
              <rect width="32" height="32" rx="7" fill="{Colors[number % Colors.Length]}"/>
              <text x="16" y="22" font-family="Segoe UI, sans-serif" font-size="17" font-weight="700"
                fill="#fff" text-anchor="middle">T</text>
            </svg>
            """;
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }
}
