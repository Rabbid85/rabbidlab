using System.Collections.Concurrent;

namespace RabbidLab.Server;

// which bots are connected, and starting and stopping them
public sealed partial class Bots
{
    private readonly ConcurrentDictionary<string, IBotLine> lines = [];
    private readonly SemaphoreSlim connecting = new(1);

    /// <summary>off, online, failed or connecting, and why it failed</summary>
    public (string State, string? Problem) StateOf(Bot bot)
    {
        if (!bot.On)
        {
            return ("off", null);
        }
        if (Connected(bot.Id) is not null)
        {
            return ("online", null);
        }
        return lines.GetValueOrDefault(bot.Id)?.Problem is { } why ? ("failed", why) : ("connecting", null);
    }

    /// <summary>the bot's connection, null while it has none</summary>
    public IBotLine? Connected(string id) => lines.GetValueOrDefault(id) is { Online: true } line ? line : null;

    /// <summary>the bot's connection, for something that needs it now</summary>
    public IBotLine Line(string id)
    {
        if (Connected(id) is { } line)
        {
            return line;
        }

        var isStopped = Read(id, bot => !bot.On);
        throw new BotProblem(isStopped ? "The bot is stopped. Start it first." : "The bot is not connected right now.");
    }

    public async Task Turn(string id, bool on, CancellationToken stop)
    {
        Change(id, bot => bot.On = on);
        await Restart(id, stop);
    }

    public async Task Restart(string id, CancellationToken stop)
    {
        await Disconnect(id);
        await Connect(id, stop);
    }

    /// <summary>connect every bot that is on and has no connection, one with a refused token waits for a new one</summary>
    public async Task ConnectAll(CancellationToken stop)
    {
        foreach (var bot in All(bot => bot.On && !lines.ContainsKey(bot.Id)))
        {
            await Connect(bot.Id, stop);
        }
    }

    private static string? ChannelName(IBotLine line, string? channel) =>
        line.Channels().FirstOrDefault(there => there.Id == channel)?.Name;

    private static void CheckChannel(IBotLine line, string channel)
    {
        var found = line.Channels().FirstOrDefault(there => there.Id == channel) ?? throw new BotProblem("That channel no longer exists.");
        if (found.Why is not null)
        {
            throw new BotProblem(found.Why);
        }
    }

    private async Task Connect(string id, CancellationToken stop)
    {
        await connecting.WaitAsync(stop);
        try
        {
            if (lines.ContainsKey(id) || Find(id) is not { On: true } bot)
            {
                return;
            }

            var line = Platform(bot.Platform).Open(id, secrets.TryDecrypt(bot.Token) ?? "", this);
            lines[id] = line;
            try
            {
                await line.Start(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning("The bot {Name} could not connect: {Why}", bot.Name, line.Problem ?? e.Message);

                // not refused, so the network may just be down and it's tried again
                if (line.Problem is null)
                {
                    await Close(id);
                }
            }
        }
        finally
        {
            connecting.Release();
        }
    }

    private async Task Disconnect(string id)
    {
        await connecting.WaitAsync();
        try
        {
            await Close(id);
        }
        finally
        {
            connecting.Release();
        }
    }

    private async Task Close(string id)
    {
        if (lines.TryRemove(id, out var line))
        {
            await line.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in lines.Keys)
        {
            await Close(id);
        }
    }
}
