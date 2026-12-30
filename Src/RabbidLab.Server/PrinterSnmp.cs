using System.Net;
using System.Net.Sockets;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using TimeoutException = Lextm.SharpSnmpLib.Messaging.TimeoutException;

namespace RabbidLab.Server;

/// <summary>SNMP v2c with the Printer MIB, RFC 3805. Few small packets, firewalls drop bursts on UDP 161</summary>
public sealed class PrinterSnmp : IPrinterSnmp
{
    private const string Community = "public";
    private const int Port = 161;
    private const int TimeoutMilliseconds = 1200;
    private const int PaceMilliseconds = 75;
    private const int MostSupplies = 10;
    private const int MaxModel = 120;

    private const string Description = "1.3.6.1.2.1.1.1.0";
    private const string DeviceName = "1.3.6.1.2.1.25.3.2.1.3.1";
    private const string Serial = "1.3.6.1.2.1.43.5.1.1.17.1";
    private const string PageCount = "1.3.6.1.2.1.43.10.2.1.4.1.1";
    private const string SupplyName = "1.3.6.1.2.1.43.11.1.1.6.1.";
    private const string SupplyMax = "1.3.6.1.2.1.43.11.1.1.8.1.";
    private const string SupplyLevel = "1.3.6.1.2.1.43.11.1.1.9.1.";

    // what the MIB says instead of a level
    private const int SomeLeft = -3;

    public PrinterDevice Ask(string ip, DateTime now)
    {
        if (!IPAddress.TryParse(ip, out var address))
        {
            return PrinterDevice.Silent(ip, now);
        }

        var printer = new IPEndPoint(address, Port);
        var about = Get(printer, Description, DeviceName, Serial, PageCount);

        // some only answer one value at a time
        var oneByOne = about is null;
        if (oneByOne && Get(printer, Description) is { } first)
        {
            about = [first[0], GetOne(printer, DeviceName), GetOne(printer, Serial), GetOne(printer, PageCount)];
        }

        if (about is null)
        {
            return PrinterDevice.Silent(ip, now);
        }

        return new PrinterDevice(
            ip,
            true,
            Model(Text(about[1]), Text(about[0])),
            Text(about[2]),
            Number(about[3]),
            ReadSupplies(printer, oneByOne),
            now);
    }

    /// <summary>null for an empty slot</summary>
    public static PrinterSupply? Supply(string? name, long? level, long? max)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (level >= 0 && max > 0)
        {
            var percent = Math.Min(100, level.Value * 100 / max.Value);
            return new PrinterSupply(name, (int) percent, false);
        }

        return new PrinterSupply(name, null, level == SomeLeft);
    }

    /// <summary>HP has no device name, its description is a list with the model after PID</summary>
    public static string? Model(string? device, string? description)
    {
        if (!string.IsNullOrWhiteSpace(device))
        {
            return device;
        }

        var start = description?.IndexOf("PID:", StringComparison.OrdinalIgnoreCase) ?? -1;
        var model = start >= 0 ? description![(start + 4)..].Split(',')[0].Trim() : description;
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        return model.Length > MaxModel ? model[..MaxModel] : model;
    }

    // slots can be skipped, so it takes a few silent ones or two empty ones in a row to stop
    private static List<PrinterSupply> ReadSupplies(IPEndPoint printer, bool oneByOne)
    {
        var supplies = new List<PrinterSupply>();
        var silent = 0;
        var empty = 0;
        for (var slot = 1; slot <= MostSupplies && silent < 3 && empty < 2; slot++)
        {
            string[] ids = [SupplyName + slot, SupplyLevel + slot, SupplyMax + slot];
            var values = oneByOne ? [.. ids.Select(id => GetOne(printer, id))] : Get(printer, ids);
            if (values is null || values.All(value => value is null))
            {
                silent++;
                continue;
            }

            silent = 0;
            if (Supply(Text(values[0]), Number(values[1]), Number(values[2])) is { } supply)
            {
                supplies.Add(supply);
                empty = 0;
            }
            else
            {
                empty++;
            }
        }

        return supplies;
    }

    // tried twice, null when nothing came back. A value the printer doesn't have is null in its place
    private static ISnmpData?[]? Get(IPEndPoint printer, params string[] ids)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            Thread.Sleep(PaceMilliseconds);
            try
            {
                List<Variable> asked = [.. ids.Select(id => new Variable(new ObjectIdentifier(id)))];
                var reply = Messenger.Get(VersionCode.V2, printer, new OctetString(Community), asked, TimeoutMilliseconds);
                return [.. ids.Select((_, index) => index < reply.Count ? ValueOf(reply[index]) : null)];
            }
            catch (Exception e) when (e is TimeoutException or SocketException or SnmpException or ErrorException)
            {
                // once more, or give up
            }
        }

        return null;
    }

    private static ISnmpData? GetOne(IPEndPoint printer, string id) => Get(printer, id)?[0];

    private static ISnmpData? ValueOf(Variable variable)
    {
        var isMissing = variable.Data.TypeCode
            is SnmpType.NoSuchObject or SnmpType.NoSuchInstance or SnmpType.EndOfMibView or SnmpType.Null;
        return isMissing ? null : variable.Data;
    }

    // serial numbers and names sometimes come padded with zeros
    private static string? Text(ISnmpData? data) => data is OctetString text ? PlainText.Line(text.ToString(), int.MaxValue) : null;

    private static long? Number(ISnmpData? data) => data switch
    {
        Integer32 number => number.ToInt32(),
        Gauge32 gauge => gauge.ToUInt32(),
        Counter32 counter => counter.ToUInt32(),
        Counter64 big => (long) big.ToUInt64(),
        _ => null,
    };
}
