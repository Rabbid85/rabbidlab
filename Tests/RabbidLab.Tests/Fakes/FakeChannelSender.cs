using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeChannelSender : IChannelSender
{
    public List<(string Kind, string Url, MailNote Note)> Sent { get; } = [];

    public Task<string?> Send(string kind, string url, MailNote note, CancellationToken stop)
    {
        Sent.Add((kind, url, note));
        return Task.FromResult<string?>(null);
    }
}
