using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using DnsClient;
using RabbidLab.Shared;
using DnsAddress = DnsClient.Protocol.AddressRecord;

namespace RabbidLab.Server;

/// <summary>runs the checks, from this server or through a client</summary>
public sealed partial class NetworkProbe(
    TimeProvider clock,
    SensorLogins? logins = null,
    ClientCommands? commands = null,
    Clients? clients = null) : ISensorProbe
{
    public async Task<Probe> Check(Sensor sensor, CancellationToken stop)
    {
        if (sensor.Expires is not null && DevTools.IsTest(sensor.Target))
        {
            return await DevTools.Check(sensor, stop);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(SensorKinds.TimeoutOf(sensor)));
        try
        {
            return await Run(sensor, limit.Token);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return Probe.Down("No response");
        }
        catch (SocketException e)
        {
            return Probe.Down(Explain(e, sensor));
        }
        catch (Exception e) when (e is JsonException or XmlException)
        {
            return Probe.Down("The address responds, but not as this type of device");
        }
        catch (Exception e) when (IsNoAnswer(e))
        {
            var isUnknownHost = e.InnerException is SocketException inner && IsUnknownHost(inner);
            return Probe.Down(isUnknownHost ? "Host not found" : "No response");
        }
    }

    private Task<Probe> Run(Sensor sensor, CancellationToken stop) => sensor.Kind switch
    {
        "port" => ConnectTo(sensor.Target, sensor.Port ?? 0, stop),
        "web" => CheckPage(sensor, stop),
        "dns" => LookUp(sensor, stop),
        "cert" => CheckCertificate(sensor, stop),
        "hw" => SignedIn(sensor, login => Redfish.Check(sensor, login, stop)),
        "nas" when sensor.Product == "synology" => SignedIn(sensor, login => Synology.Check(sensor, login, stop)),
        "nas" => SignedIn(sensor, login => TrueNas.Check(sensor, login, stop)),
        "vmware" => SignedIn(sensor, login => VMware.Check(sensor, login, stop)),
        "unifi" => SignedIn(sensor, login => UniFi.Check(sensor, login, stop)),
        "snmp" => SignedIn(sensor, login => Snmp.Check(sensor, login, stop)),
        "svc" or "disk" => AskClient(sensor, stop),
        _ => PingHost(sensor, stop),
    };

    private static bool IsNoAnswer(Exception e) =>
        e is IOException or HttpRequestException or PingException or AuthenticationException
            or DnsResponseException or InvalidOperationException or UriFormatException;

    private static bool IsUnknownHost(SocketException e) =>
        e.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain;

    private static string Explain(SocketException e, Sensor sensor)
    {
        if (IsUnknownHost(e))
        {
            return "Host not found";
        }
        return e.SocketErrorCode switch
        {
            SocketError.ConnectionRefused when sensor.Kind == "ping" => "Connection refused",
            SocketError.ConnectionRefused => $"Port {sensor.Port ?? 443} is closed",
            SocketError.NetworkUnreachable or SocketError.HostUnreachable => "Host unreachable",
            _ => "No response",
        };
    }

    private async Task<Probe> SignedIn(Sensor sensor, Func<Login, Task<Probe>> check)
    {
        var login = sensor.Typed ?? logins?.Get(sensor.Login);
        return login is null
            ? Probe.Down("No credentials. Edit the sensor and select credentials")
            : await check(login);
    }

    private static async Task<Probe> PingHost(Sensor sensor, CancellationToken stop)
    {
        // a second under our own limit, so ping gets to say it timed out
        var wait = TimeSpan.FromSeconds(sensor.Timeout is { } seconds ? seconds - 1 : 3);
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(sensor.Target, wait, cancellationToken: stop);
        return reply.Status switch
        {
            IPStatus.Success => new Probe(true, (int) reply.RoundtripTime),
            IPStatus.TimedOut => Probe.Down("Request timed out"),
            IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable => Probe.Down("Host unreachable"),
            _ => Probe.Down("No response"),
        };
    }

    private static async Task<Probe> ConnectTo(string host, int port, CancellationToken stop)
    {
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        var watch = Stopwatch.StartNew();
        await socket.ConnectAsync(host, port, stop);
        return new Probe(true, (int) watch.ElapsedMilliseconds);
    }

    private static async Task<Probe> LookUp(Sensor sensor, CancellationToken stop)
    {
        var watch = Stopwatch.StartNew();
        var found = string.IsNullOrWhiteSpace(sensor.Server)
            ? await Dns.GetHostAddressesAsync(sensor.Target, stop)
            : await AskServer(sensor, sensor.Server, stop);
        if (found.Length == 0)
        {
            return Probe.Down("Name not found");
        }

        var ms = (int) watch.ElapsedMilliseconds;
        var list = string.Join(", ", found.Take(3).Select(address => address.ToString()));
        if (IPAddress.TryParse(sensor.Address, out var expected) && !found.Any(address => IsSame(address, expected)))
        {
            return Probe.Down($"Resolves to {list}, expected {sensor.Address}");
        }
        return new Probe(true, ms, $"Resolves to {list}");
    }

    private static bool IsSame(IPAddress one, IPAddress other) => Addresses.Normal(one).Equals(Addresses.Normal(other));

    private static async Task<IPAddress[]> AskServer(Sensor sensor, string server, CancellationToken stop)
    {
        var address = IPAddress.TryParse(server, out var typed)
            ? typed
            : (await Dns.GetHostAddressesAsync(server, stop)).First();
        var client = new LookupClient(new LookupClientOptions(address)
        {
            Timeout = TimeSpan.FromSeconds(sensor.Timeout ?? 3),
            Retries = 0,
            UseCache = false,
        });

        var answer = await client.QueryAsync(sensor.Target, QueryType.A, cancellationToken: stop);
        if (!answer.HasError && answer.Answers.Count == 0)
        {
            answer = await client.QueryAsync(sensor.Target, QueryType.AAAA, cancellationToken: stop);
        }
        return answer.HasError ? [] : [.. answer.Answers.OfType<DnsAddress>().Select(record => record.Address)];
    }

    private async Task<Probe> AskClient(Sensor sensor, CancellationToken stop)
    {
        if (commands is null || clients?.Find(sensor.Seat ?? "") is not { } client)
        {
            return Probe.Down("The computer is no longer in Devices");
        }
        if (!commands.Listening(client.Id))
        {
            return Probe.Down($"The client on {client.Computer} is not connected");
        }

        var isService = sensor.Kind == "svc";
        var order = new AccountOrder
        {
            Action = isService ? AccountOrder.Service : AccountOrder.Disk,
            Name = isService ? sensor.Service : sensor.Drive,
        };
        var watch = Stopwatch.StartNew();
        var answer = await commands.Send(client.Id, order, stop);
        var ms = (int) watch.ElapsedMilliseconds;
        if (answer is null)
        {
            return Probe.Down($"The client on {client.Computer} did not respond");
        }
        if (!answer.Ok)
        {
            return Probe.Down(answer.Error ?? "The client could not read the value");
        }
        return isService ? ServiceState(answer, client.Computer, ms) : FreeSpace(sensor, answer, client.Computer, ms);
    }

    private static Probe ServiceState(AccountAnswer answer, string computer, int ms)
    {
        var state = SplitWords(answer.State);
        return new Probe(answer.State == "Running", ms, state)
        {
            Title = $"{answer.Detail} is {PlainText.LowerFirst(state)} on {computer}",
            Detail = $"Startup type: {SplitWords(answer.StartType)} · client responded in {ms} ms",
        };
    }

    private static Probe FreeSpace(Sensor sensor, AccountAnswer answer, string computer, int ms)
    {
        var free = answer.Free ?? 0;
        var total = answer.Total ?? 0;
        var percent = 100.0 * free / Math.Max(1, total);
        var limit = sensor.WarnFree ?? SensorKinds.WarnFree;
        var note = $"{sensor.Drive} has {percent:0} % free";
        var label = string.IsNullOrEmpty(answer.Detail) ? "" : $" · {answer.Detail}";
        return new Probe(true, ms, note, Warn: percent < limit)
        {
            Title = $"{note} on {computer}",
            Detail = $"{free / 1e9:0} GB free of {total / 1e9:0} GB{label} · warning below {limit} %",
            Reading = new DeviceReading
            {
                StoresName = "Drives",
                Stores = [new StoreReading(sensor.Drive ?? "Drive", total, total - free).WithLimit(limit)],
            },
        };
    }

    // StopPending to Stop pending
    private static string SplitWords(string? word)
    {
        if (string.IsNullOrEmpty(word))
        {
            return "Unknown";
        }
        var words = CapitalInside().Replace(word, " ").ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CapitalInside();
}
