using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what the printers themselves say over SNMP, kept for 6 hours</summary>
public sealed partial class PrinterDevices(IPrinterSnmp snmp, TimeProvider? clock = null)
{
    // a burst of SNMP across a site link looks like a scan to its firewall
    private const int AtOnce = 4;
    private const int Most = 500;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(6);
    private static readonly TimeSpan RefreshGap = TimeSpan.FromMinutes(1);

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Lock gate = new();
    private readonly Dictionary<string, PrinterDevice> known = [];
    private readonly HashSet<string> asking = [];
    private readonly SemaphoreSlim slots = new(AtOnce);
    private DateTime? refreshed;

    /// <summary>how long a read waits for the printers it just started asking</summary>
    public TimeSpan Wait { get; init; } = TimeSpan.FromSeconds(3);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>asks the ones it doesn't know yet, then gives what there is</summary>
    public async Task<(List<PrinterDevice> Devices, bool Asking)> Read(IEnumerable<string> addresses, bool again, CancellationToken stop)
    {
        var ips = addresses.Where(address => !string.IsNullOrEmpty(address)).Distinct().Take(Most).ToList();
        var started = Start(ips, again);
        if (started.Count > 0)
        {
            await Task.WhenAny(Task.WhenAll(started), Task.Delay(Wait, stop));
        }

        lock (gate)
        {
            return ([.. ips.Where(known.ContainsKey).Select(ip => known[ip])], ips.Any(asking.Contains));
        }
    }

    /// <summary>the address in a computer's printer, null when it has none or it's a public one</summary>
    public static string? IpOf(DevicePrinter printer)
    {
        var ip = AnyIpOf(printer);
        return IsPrivate(ip) ? ip : null;
    }

    /// <summary>also link-local, 169.254</summary>
    public static bool IsPrivate(string? ip) =>
        IPAddress.TryParse(ip, out var address)
        && address.AddressFamily == AddressFamily.InterNetwork
        && address.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [169, 254, ..];

    private static string? AnyIpOf(DevicePrinter printer)
    {
        if (printer.Kind is "tcpip" or "lpr"
            && IPAddress.TryParse(printer.Address, out var address)
            && address.AddressFamily == AddressFamily.InterNetwork)
        {
            return address.ToString();
        }

        // WSD printers have it in their location, http://192.168.3.20:3911/
        var web = WebAddress().Match(printer.Location ?? "");
        return PrintServers.IpIn(web.Success ? web.Groups[1].Value : printer.Port);
    }

    [GeneratedRegex(@"^https?://(\d{1,3}(?:\.\d{1,3}){3})(?:[:/]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex WebAddress();

    private List<Task> Start(List<string> ips, bool again)
    {
        lock (gate)
        {
            var now = Now;
            var askAll = again && (refreshed is not { } last || now - last > RefreshGap);
            if (askAll)
            {
                refreshed = now;
            }

            var started = new List<Task>();
            foreach (var ip in ips)
            {
                var isKnown = known.TryGetValue(ip, out var device) && now - device.At <= KeepFor;
                if ((askAll || !isKnown) && asking.Add(ip))
                {
                    started.Add(Task.Run(() => Ask(ip), CancellationToken.None));
                }
            }

            return started;
        }
    }

    private async Task Ask(string ip)
    {
        await slots.WaitAsync();
        try
        {
            var device = AskOrSilent(ip);
            lock (gate)
            {
                known[ip] = device;
            }
        }
        finally
        {
            slots.Release();
            lock (gate)
            {
                asking.Remove(ip);
            }
        }
    }

    private PrinterDevice AskOrSilent(string ip)
    {
        var now = Now;
        try
        {
            return snmp.Ask(ip, now);
        }
        catch (Exception)
        {
            return PrinterDevice.Silent(ip, now);
        }
    }
}
