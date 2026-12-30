using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>sends Wake-on-LAN packets from this server</summary>
public interface IWakeSender
{
    /// <summary>the networks this server is on</summary>
    IReadOnlyList<(IPAddress Address, int Prefix)> Networks();

    /// <summary>how many packets went out</summary>
    int Send(IPAddress from, int prefix, IReadOnlyList<byte[]> macs);
}

public sealed class WakeSender : IWakeSender
{
    public IReadOnlyList<(IPAddress Address, int Prefix)> Networks() => WakeOnLan.Networks();

    public int Send(IPAddress from, int prefix, IReadOnlyList<byte[]> macs) => WakeOnLan.Send(from, prefix, macs);
}

/// <summary>Via is who sent it</summary>
public sealed record WakeResult(string Client, string Computer, List<string> Via, string? Problem);

public sealed record WakeForm(List<string>? Clients);

/// <summary>wakes computers. Routers don't pass broadcasts on, so on other networks a client that's online there sends it</summary>
public sealed class Waker(Clients clients, Inventories inventories, ClientCommands commands, IWakeSender sender)
{
    public const string Server = "this server";

    /// <summary>most computers in one go</summary>
    public const int Most = 50;

    /// <summary>the first client that reports its network cards and passes packets on</summary>
    public static readonly Version From = new(1, 1, 195);

    private const int Relays = 2;
    private static readonly TimeSpan RelayWait = TimeSpan.FromSeconds(10);

    private sealed record Network(IPAddress Address, int Prefix)
    {
        public bool Has(IPAddress other) => WakeOnLan.SameNetwork(Address, other, Prefix);
    }

    public async Task<List<WakeResult>> Wake(IReadOnlyList<Client> targets, CancellationToken stop)
    {
        var ours = ServerNetworks();
        return [.. await Task.WhenAll(targets.Select(c => WakeOne(c, ours, stop)))];
    }

    private List<Network> ServerNetworks()
    {
        try
        {
            return [.. sender.Networks().Select(n => new Network(n.Address, n.Prefix))];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private async Task<WakeResult> WakeOne(Client client, List<Network> ours, CancellationToken stop)
    {
        var cards = inventories.Get(client.Id)?.Nics ?? [];
        List<byte[]> macs = [.. cards.Select(n => WakeOnLan.Mac(n.Mac)).OfType<byte[]>()];
        if (macs.Count == 0)
        {
            return Failed(client, $"The network card of {client.Computer} is not known yet. Client {From} or later reports it a few minutes after it starts.");
        }

        List<Network> theirs = [];
        foreach (var card in cards)
        {
            if (card.Prefix > 0 && IPAddress.TryParse(card.Ip, out var ip))
            {
                theirs.Add(new Network(ip, card.Prefix));
            }
        }

        var lastSeen = IPAddress.TryParse(client.Address, out var address) ? Addresses.Normal(address) : null;
        var shared = ours.Where(o => theirs.Exists(t => o.Has(t.Address)) || (lastSeen is not null && o.Has(lastSeen))).ToList();
        var away = theirs.Where(t => !ours.Exists(o => o.Has(t.Address))).ToList();
        List<string> via = [];
        if (SendFromHere(shared, macs))
        {
            via.Add(Server);
        }

        if (away.Count > 0)
        {
            via.AddRange(await SendThroughClients(client, away, macs, stop));
        }

        if (via.Count > 0)
        {
            return new WakeResult(client.Id, client.Computer, via, null);
        }

        if (away.Count > 0)
        {
            var network = WakeOnLan.Network(away[0].Address, away[0].Prefix);
            return Failed(client, $"{client.Computer} was last seen on {network}. This server is not on that network, and no online computer there has client {From} or later to relay the wake-up packet.");
        }

        var isUnknown = theirs.Count == 0 && lastSeen is null;
        return Failed(client, isUnknown ? $"The network of {client.Computer} is unknown." : "Could not send the wake-up packet on that network.");
    }

    private static WakeResult Failed(Client client, string problem) => new(client.Id, client.Computer, [], problem);

    private bool SendFromHere(List<Network> networks, List<byte[]> macs)
    {
        var hasSent = false;
        foreach (var network in networks)
        {
            try
            {
                hasSent |= sender.Send(network.Address, network.Prefix, macs) > 0;
            }
            catch (SocketException)
            {
                // the other networks still get a try
            }
        }

        return hasSent;
    }

    /// <summary>the names of the computers that passed it on</summary>
    private async Task<IEnumerable<string>> SendThroughClients(Client target, List<Network> away, List<byte[]> macs, CancellationToken stop)
    {
        bool IsThere(DeviceNic card) => IPAddress.TryParse(card.Ip, out var ip) && away.Exists(n => n.Has(ip));

        bool CanRelay(Client client) =>
            client.Id != target.Id
            && client.Approved is not null
            && clients.IsOnline(client)
            && commands.Listening(client.Id)
            && Version.TryParse(client.Version, out var version)
            && version >= From
            && (inventories.Get(client.Id)?.Nics ?? []).Exists(IsThere);

        var relays = clients.All().Where(CanRelay).Take(Relays).ToList();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(RelayWait);
        List<string> addresses = [.. macs.Select(WakeOnLan.Text)];
        var answers = await Task.WhenAll(relays.Select(r =>
            commands.Send(r.Id, new AccountOrder { Action = AccountOrder.Wake, Macs = addresses }, limit.Token)));
        return relays.Where((_, i) => answers[i]?.Ok == true).Select(r => r.Computer);
    }
}
