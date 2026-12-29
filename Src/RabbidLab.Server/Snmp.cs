using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using SnmpTimeout = Lextm.SharpSnmpLib.Messaging.TimeoutException;

namespace RabbidLab.Server;

/// <summary>reads one thing over SNMP v2c or v3: uptime, a UPS, a switch port or any OID</summary>
public static class Snmp
{
    public static readonly string[] Values = ["uptime", "ups", "iface", "oid"];
    public static readonly string[] Parts = ["uptime", "battery", "power", "iface", "oid"];

    private const string SysDescr = "1.3.6.1.2.1.1.1.0";
    private const string SysUpTime = "1.3.6.1.2.1.1.3.0";
    private const string SysName = "1.3.6.1.2.1.1.5.0";
    private const string UpsCharge = "1.3.6.1.2.1.33.1.2.4.0";
    private const string UpsSource = "1.3.6.1.2.1.33.1.4.1.0";
    private const string ApcCharge = "1.3.6.1.4.1.318.1.1.1.2.2.1.0";
    private const string ApcSource = "1.3.6.1.4.1.318.1.1.1.4.1.1.0";
    private const string PortState = "1.3.6.1.2.1.2.2.1.8";
    private const string PortSwitchedOn = "1.3.6.1.2.1.2.2.1.7";

    // the library blocks and won't be cancelled, so past the limit we just stop waiting for it
    public static Task<Probe> Check(Sensor sensor, Login login, CancellationToken stop) =>
        Task.Run(() => Read(sensor, login), stop).WaitAsync(stop);

    private static Probe Read(Sensor sensor, Login login)
    {
        var watch = Stopwatch.StartNew();
        if (FindAddress(sensor.Target) is not { } address)
        {
            return Probe.Down("Host not found");
        }

        var device = new SnmpDevice(new IPEndPoint(address, sensor.Port ?? 161), login);
        try
        {
            var system = device.Get(SysName, SysDescr, SysUpTime);
            var ms = (int) watch.ElapsedMilliseconds;
            var parts = sensor.Value switch
            {
                "ups" => ReadUps(device),
                "iface" => [ReadPort(device, sensor.Interface ?? "")],
                "oid" => [ReadValue(device, sensor.Oid ?? SysUpTime)],
                _ => [new ProbePart("uptime", "Uptime", Describe(system[2]), "ok")],
            };

            var about = system[1].ToString() ?? "";
            return Probe.OfParts(sensor, parts, ms) with
            {
                Title = $"SNMP {(device.IsVersion3 ? "v3" : "v2c")} responded in {ms} ms",
                Detail = $"sysName {system[0]} · {(about.Length > 70 ? about[..70] + "…" : about)}",
            };
        }
        catch (SnmpTimeout)
        {
            return Probe.Down(device.IsVersion3
                ? "No response. Check the address and the SNMPv3 user"
                : "No response. Check the address and the community string");
        }
        catch (SnmpProblem problem)
        {
            return Probe.Down(problem.Message);
        }
        catch (Exception e) when (e is SnmpException or SocketException)
        {
            return Probe.Down($"SNMP error: {e.Message}");
        }
    }

    private static IPAddress? FindAddress(string target)
    {
        if (IPAddress.TryParse(target, out var typed))
        {
            return typed;
        }
        try
        {
            // plenty of cards only listen on v4
            return Dns.GetHostAddresses(target).MinBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1);
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private enum PowerSource
    {
        Line,
        Battery,
        Bypass,
        None,
    }

    // APC doesn't always do the standard one, it has its own
    private static List<ProbePart> ReadUps(SnmpDevice device)
    {
        var standard = device.Get(UpsCharge, UpsSource);
        var charge = Number(standard[0]);
        PowerSource? source = Number(standard[1]) switch
        {
            2 => PowerSource.None,
            4 => PowerSource.Bypass,
            5 => PowerSource.Battery,
            _ => PowerSource.Line,
        };
        if (charge is null)
        {
            var apc = device.Get(ApcCharge, ApcSource);
            charge = Number(apc[0]);
            source = Number(apc[1]) switch
            {
                null => null,
                3 => PowerSource.Battery,
                4 or 6 => PowerSource.Bypass,
                _ => PowerSource.Line,
            };
        }

        var parts = new List<ProbePart>();
        if (charge is { } percent)
        {
            parts.Add(new ProbePart("battery", "Battery charge", $"{percent} %", ChargeState(percent)));
        }
        if (source is { } from)
        {
            parts.Add(PowerPart(from));
        }
        return parts.Count > 0
            ? parts
            : throw new SnmpProblem("The device responds, but not as a UPS (no UPS-MIB or APC values)");
    }

    private static string ChargeState(int percent) => percent switch
    {
        < 20 => "bad",
        < 50 => "warn",
        _ => "ok",
    };

    private static ProbePart PowerPart(PowerSource source)
    {
        var (now, state) = source switch
        {
            PowerSource.Battery => ("On battery", "warn"),
            PowerSource.Bypass => ("On bypass", "warn"),
            PowerSource.None => ("No output", "bad"),
            _ => ("On line power", "ok"),
        };
        return new ProbePart("power", "Power", now, state);
    }

    private static ProbePart ReadPort(SnmpDevice device, string name)
    {
        if (device.FindPort(name) is not { } index)
        {
            var some = string.Join(", ", device.PortNames().Take(10));
            throw new SnmpProblem($"No interface named {name}. Available interfaces: {some}");
        }

        var status = device.Get($"{PortState}.{index}", $"{PortSwitchedOn}.{index}");
        var isDisabled = Number(status[1]) == 2;
        var (now, state) = Number(status[0]) switch
        {
            _ when isDisabled => ("Disabled", "warn"),
            1 => ("Up", "ok"),
            5 => ("Dormant", "ok"),
            7 => ("Down: no link", "bad"),
            _ => ("Down", "bad"),
        };
        return new ProbePart("iface", $"Interface {name}", now, state);
    }

    private static ProbePart ReadValue(SnmpDevice device, string oid)
    {
        var value = device.Get(oid)[0];
        return value.TypeCode is SnmpType.NoSuchObject or SnmpType.NoSuchInstance or SnmpType.EndOfMibView
            ? throw new SnmpProblem($"No value at OID {oid}")
            : new ProbePart("oid", oid, Describe(value), "ok");
    }

    private static int? Number(ISnmpData data) => data switch
    {
        Integer32 number => number.ToInt32(),
        Gauge32 gauge => (int) gauge.ToUInt32(),
        Counter32 counter => (int) counter.ToUInt32(),
        _ => null,
    };

    private static string Describe(ISnmpData data)
    {
        if (data is not TimeTicks ticks)
        {
            return data.ToString() ?? "";
        }

        var time = ticks.ToTimeSpan();
        if (time.TotalDays >= 1)
        {
            return $"Up {PlainText.Count((int) time.TotalDays, "day", "days")}";
        }
        return time.TotalHours >= 1
            ? $"Up {PlainText.Count((int) time.TotalHours, "hour", "hours")}"
            : $"Up {PlainText.Count((int) time.TotalMinutes, "minute", "minutes")}";
    }
}
