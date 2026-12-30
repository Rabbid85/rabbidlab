using RabbidLab.Updater;

namespace RabbidLab.Tests;

public sealed class FakeUpdateSource : IUpdateSource
{
    public UpdateOffer? Offer { get; set; }

    public DateTime? CheckedAt { get; set; } // a test can make the last check older

    public string? Problem { get; set; }

    public int Checks { get; private set; }

    public Task Check(CancellationToken cancel)
    {
        Checks++;
        CheckedAt = DateTime.UtcNow;
        return Task.CompletedTask;
    }

    public Task Fetch(UpdateOffer offer, Func<Stream, CancellationToken, Task> read, CancellationToken cancel) =>
        throw new InvalidOperationException("the stand-in source has nothing to hand over");
}
