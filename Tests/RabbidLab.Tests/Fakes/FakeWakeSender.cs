using System.Net;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

public sealed class FakeWakeSender : IWakeSender
{
    public List<(IPAddress Address, int Prefix)> Mine { get; } = [(IPAddress.Parse("192.0.2.10"), 24)];

    public List<(string From, List<string> Macs)> Sent { get; } = [];

    public IReadOnlyList<(IPAddress Address, int Prefix)> Networks() => Mine;

    public int Send(IPAddress from, int prefix, IReadOnlyList<byte[]> macs)
    {
        lock (Sent)
        {
            Sent.Add((from.ToString(), [.. macs.Select(WakeOnLan.Text)]));
        }

        return macs.Count * 6;
    }
}
