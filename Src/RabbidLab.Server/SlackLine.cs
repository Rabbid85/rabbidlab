namespace RabbidLab.Server;

/// <summary>a Slack bot. It only posts, so there is no open connection: online means Slack took its token</summary>
public sealed class SlackLine(SlackApi api, TimeProvider clock, ILogger log) : IBotLine
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    private readonly CancellationTokenSource closed = new();
    private IReadOnlyList<BotChannel> channels = [];
    private DateTimeOffset readAt;
    private int isReading;

    public bool Online { get; private set; }
    public string? Problem { get; private set; }

    public Task Start(CancellationToken stop) => Try(async () =>
    {
        await api.Read("auth.test", stop);
        channels = await api.Channels(stop);
        readAt = clock.GetUtcNow();
        Online = true;
        return true;
    });

    /// <summary>as last read, after a minute they are read again for the next time</summary>
    public IReadOnlyList<BotChannel> Channels()
    {
        if (clock.GetUtcNow() - readAt > Fresh && Interlocked.Exchange(ref isReading, 1) == 0)
        {
            readAt = clock.GetUtcNow();
            _ = Task.Run(ReadChannels);
        }
        return channels;
    }

    private async Task ReadChannels()
    {
        try
        {
            channels = await Try(() => api.Channels(closed.Token));
        }
        catch (BotProblem e)
        {
            log.LogWarning("The Slack channels could not be read: {Why}", e.Message);
        }
        finally
        {
            isReading = 0;
        }
    }

    public Task<string> Post(string channel, BotMessage message) => Try(async () =>
    {
        CheckChannel(channel);
        var post = await api.Send("chat.postMessage", new { channel, attachments = Card(message) }, closed.Token);
        return SlackApi.Text(post, "ts");
    });

    public Task Edit(string channel, string post, BotMessage message) =>
        Try(() => api.Send("chat.update", new { channel, ts = post, attachments = Card(message) }, closed.Token));

    public Task Delete(string channel, string post) => Try(async () =>
    {
        try
        {
            await api.Send("chat.delete", new { channel, ts = post }, closed.Token);
        }
        catch (SlackRefused e) when (e.Code == "message_not_found")
        {
            // deleted in Slack already
        }
        return true;
    });

    private void CheckChannel(string channel)
    {
        var found = channels.FirstOrDefault(there => there.Id == channel) ?? throw new BotProblem("That channel no longer exists.");
        if (found.Why is not null)
        {
            throw new BotProblem(found.Why);
        }
    }

    private static object[] Card(BotMessage message) =>
    [
        new
        {
            fallback = Escape(message.Title.Length > 0 ? message.Title : message.Text),
            color = $"#{message.Color:X6}",
            title = Escape(message.Title),
            text = Escape(message.Text),
        },
    ];

    /// <summary>or Slack reads links in it, and <!channel> pings everyone</summary>
    internal static string Escape(string text) => text
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;");

    private Task<T> Try<T>(Func<Task<T>> work) => SlackPlatform.Try(async () =>
    {
        try
        {
            return await work();
        }
        catch (SlackRefused e) when (e.IsToken)
        {
            Online = false;
            Problem = e.Explain();
            throw;
        }
    });

    public ValueTask DisposeAsync()
    {
        Online = false;
        closed.Cancel();
        return ValueTask.CompletedTask;
    }
}
