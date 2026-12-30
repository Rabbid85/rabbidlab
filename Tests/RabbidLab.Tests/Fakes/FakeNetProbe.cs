using System.Net;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>a pretend network, Hosts is what answers</summary>
public sealed class FakeNetProbe : INetProbe
{
    public sealed record Host(bool Pings, int? Ms, int? Ttl, int[] Ports, string? Mac, string? Dns, string? NetBios, string? Snmp);

    public Dictionary<string, Host> Hosts { get; } = [];

    public IReadOnlyList<LocalNet> Local { get; set; } = [];

    public string? Gateway { get; set; }

    private Host? Of(IPAddress ip) => Hosts.GetValueOrDefault(ip.ToString());

    public TimeSpan Pace { get; set; } = TimeSpan.Zero;

    // in the order they were asked
    public List<(string Ip, long At)> Pinged { get; } = [];

    public List<TimeSpan> Waits { get; } = [];

    // an empty address stays busy until this is let go
    public TaskCompletionSource? Hold { get; set; }

    public async Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip, TimeSpan wait, CancellationToken stop)
    {
        lock (Pinged)
        {
            Pinged.Add((ip.ToString(), System.Diagnostics.Stopwatch.GetTimestamp()));
            Waits.Add(wait);
        }

        if (Hold is { } hold && Of(ip) is null)
        {
            await hold.Task;
        }

        return Of(ip) is { Pings: true } h ? (true, h.Ms, h.Ttl) : (false, (int?) null, (int?) null);
    }

    public Task<bool?> Tcp(IPAddress ip, int port, CancellationToken stop) =>
        Task.FromResult(Of(ip)?.Ports.Contains(port));

    public Dictionary<string, string> Arp() => Hosts.Where(h => h.Value.Mac is not null).ToDictionary(h => h.Key, h => h.Value.Mac!);

    // their DNS lookup never comes back
    public HashSet<string> Stuck { get; } = [];

    public Task<string?> Dns(IPAddress ip, CancellationToken stop) =>
        Stuck.Contains(ip.ToString())
            ? new TaskCompletionSource<string?>().Task
            : Task.FromResult(Of(ip)?.Dns);

    public Task<(string? Name, string? Mac)> NetBios(IPAddress ip, CancellationToken stop) =>
        Task.FromResult((Of(ip)?.NetBios, Of(ip)?.NetBios is null ? null : Of(ip)?.Mac));

    public Task<(string? Descr, string? Name)> Snmp(IPAddress ip, string community, CancellationToken stop) =>
        Task.FromResult((Of(ip)?.Snmp, (string?) null));

    // pages go by address and port, the other two by address
    public Dictionary<string, string> Pages { get; } = [];

    public Dictionary<string, string> Certificates { get; } = [];

    public Dictionary<string, string> Banners { get; } = [];

    public Task<string?> Page(IPAddress ip, int port, bool tls, CancellationToken stop) =>
        Task.FromResult(Pages.GetValueOrDefault($"{ip}:{port}"));

    public Task<string?> Certificate(IPAddress ip, int port, CancellationToken stop) =>
        Task.FromResult(Certificates.GetValueOrDefault(ip.ToString()));

    public Task<string?> Banner(IPAddress ip, int port, CancellationToken stop) =>
        Task.FromResult(Banners.GetValueOrDefault(ip.ToString()));

    public IReadOnlyList<string> Gateways() => Gateway is null ? [] : [Gateway];

    public IReadOnlyList<LocalNet> LocalNetworks() => Local;
}
