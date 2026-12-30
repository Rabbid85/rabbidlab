using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using SnmpTimeout = Lextm.SharpSnmpLib.Messaging.TimeoutException;

namespace RabbidLab.Server;

/// <summary>the real network, the way Windows reaches it</summary>
public sealed partial class WindowsNetProbe : INetProbe
{
    private const int LongestSnmpText = 200;
    private const int SnmpWaitMs = 700;

    private static readonly TimeSpan PortWait = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan DnsWait = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan NetBiosWait = TimeSpan.FromMilliseconds(900);

    public async Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip, TimeSpan wait, CancellationToken stop)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, wait, cancellationToken: stop);
            if (reply.Status == IPStatus.Success)
            {
                return (true, (int) reply.RoundtripTime, reply.Options?.Ttl);
            }
        }
        catch (PingException)
        {
            // no route to it, same as no answer
        }
        return (false, null, null);
    }

    public async Task<bool?> Tcp(IPAddress ip, int port, CancellationToken stop)
    {
        using var limit = LimitTo(PortWait, stop);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(ip, port, limit.Token);
            return true;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return false;
        }
        catch (Exception e) when (e is SocketException || IsTimeout(e, stop))
        {
            return null;
        }
    }

    public async Task<string?> Dns(IPAddress ip, CancellationToken stop)
    {
        var lookup = System.Net.Dns.GetHostEntryAsync(ip.ToString(), stop);
        try
        {
            return (await lookup.WaitAsync(DnsWait, stop)).HostName;
        }
        catch (Exception e) when (e is SocketException or System.TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    public async Task<(string? Name, string? Mac)> NetBios(IPAddress ip, CancellationToken stop)
    {
        using var limit = LimitTo(NetBiosWait, stop);
        using var udp = new UdpClient();
        try
        {
            await udp.SendAsync(NetBiosStatus.Question, new IPEndPoint(ip, NetBiosStatus.Port), limit.Token);
            var answer = await udp.ReceiveAsync(limit.Token);
            return NetBiosStatus.Read(answer.Buffer);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return (null, null);
        }
    }

    // the library blocks, so it gets a thread of its own
    public Task<(string? Descr, string? Name)> Snmp(IPAddress ip, string community, CancellationToken stop) =>
        Task.Run(() => AskSnmp(ip, community), stop);

    private static (string? Descr, string? Name) AskSnmp(IPAddress ip, string community)
    {
        List<Variable> questions = [new(new ObjectIdentifier("1.3.6.1.2.1.1.1.0")), new(new ObjectIdentifier("1.3.6.1.2.1.1.5.0"))];
        try
        {
            var answers = Messenger.Get(VersionCode.V2, new IPEndPoint(ip, 161), new OctetString(community), questions, SnmpWaitMs);
            return (SnmpText(answers.ElementAtOrDefault(0)), SnmpText(answers.ElementAtOrDefault(1)));
        }
        catch (Exception e) when (e is SnmpTimeout or SocketException or SnmpException)
        {
            return (null, null);
        }
    }

    private static string? SnmpText(Variable? answer)
    {
        var text = PlainText.Trimmed((answer?.Data as OctetString)?.ToString());
        return text?.Length > LongestSnmpText ? text[..LongestSnmpText] : text;
    }

    public Dictionary<string, string> Arp() => OperatingSystem.IsWindows() ? ArpTable.Read() : [];

    public IReadOnlyList<string> Gateways()
    {
        var gateways = NetworkInterface.GetAllNetworkInterfaces()
            .Where(card => card.OperationalStatus == OperationalStatus.Up)
            .SelectMany(card => card.GetIPProperties().GatewayAddresses)
            .Select(gateway => gateway.Address)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork);
        return [.. gateways.Select(address => address.ToString()).Distinct()];
    }

    public IReadOnlyList<LocalNet> LocalNetworks() => ServerNetworks.Read();

    private static CancellationTokenSource LimitTo(TimeSpan wait, CancellationToken stop)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(wait);
        return limit;
    }

    // ran out of time, nobody told us to stop
    private static bool IsTimeout(Exception e, CancellationToken stop) =>
        e is OperationCanceledException && !stop.IsCancellationRequested;
}
