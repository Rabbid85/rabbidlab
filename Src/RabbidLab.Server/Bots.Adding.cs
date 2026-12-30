namespace RabbidLab.Server;

/// <summary>Tell is which channel hears about what, by event. Without a server it goes in the first one the token has</summary>
public sealed record NewBot(
    string? Platform,
    string? Token,
    string? Server = null,
    string? Name = null,
    IReadOnlyDictionary<string, string>? Tell = null);

// adding and removing bots, and what signs them in
public sealed partial class Bots
{
    private const int MostBots = 20;
    private const int LongestName = 80;

    /// <summary>see what a token is, nothing is saved</summary>
    public Task<BotFound> Check(string? platform, string? token, CancellationToken stop)
    {
        var chosen = Platform(platform);
        return PlainText.Trimmed(token) is { } given ? chosen.Check(given, stop) : throw new BotProblem("Paste the bot token.");
    }

    public async Task<Bot> Add(NewBot wanted, string by, CancellationToken stop)
    {
        var found = await Check(wanted.Platform, wanted.Token, stop);
        var name = PlainText.Trimmed(wanted.Name) ?? found.Name;
        if (name.Length > LongestName)
        {
            throw new BotProblem($"The name can be up to {LongestName} characters.");
        }

        var server = found.Servers.FirstOrDefault(one => string.IsNullOrEmpty(wanted.Server) || one.Id == wanted.Server)
            ?? throw new BotProblem($"{found.Name} is not in a server yet. Add it to one first.");
        var token = wanted.Token!.Trim();
        var bot = new Bot
        {
            Id = Ids.New(),
            Platform = wanted.Platform!,
            Name = name,
            Token = secrets.Encrypt(token),
            Server = server.Id,
            ServerName = server.Name,
            Features = [Notify],
            Tell = WhereToTell(wanted, server),
            By = by,
            Added = Now,
            Log = [new BotLogLine(Now, by, "Bot added")],
        };

        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Bots.Count >= MostBots)
            {
                throw new BotProblem($"There can be up to {MostBots} bots.");
            }
            if (saved.Bots.Any(other => HasToken(other, token)))
            {
                throw new BotProblem($"{name} is already in the list.");
            }

            saved.Bots.Add(bot);
            file.Save(saved);
        }

        await Connect(bot.Id, stop);
        return JsonStyle.Copy(bot);
    }

    // only events this platform has, in channels the bot can post in
    private static Dictionary<string, string> WhereToTell(NewBot wanted, BotServer server)
    {
        var events = Events.Where(news => CanTell(wanted.Platform!, news)).Select(news => news.Id).ToHashSet();
        var channels = server.Channels.Where(channel => channel.Why is null).Select(channel => channel.Id).ToHashSet();
        var tell = wanted.Tell ?? new Dictionary<string, string>();
        return tell.Where(line => events.Contains(line.Key) && channels.Contains(line.Value)).ToDictionary();
    }

    private bool HasToken(Bot bot, string token) => secrets.TryDecrypt(bot.Token) == token;

    public async Task NewToken(string id, string? token, CancellationToken stop)
    {
        var bot = Get(id);
        var found = await Check(bot.Platform, token, stop);
        if (found.Servers.All(server => server.Id != bot.Server))
        {
            throw new BotProblem($"This token is for {found.Name}, which is not in {bot.ServerName}.");
        }

        var given = token!.Trim();
        if (All(other => other.Id != id && HasToken(other, given)) is [var taken, ..])
        {
            throw new BotProblem($"This token is for {taken.Name}, which is already in the list.");
        }

        Change(id, saved =>
        {
            saved.Token = secrets.Encrypt(given);
            saved.Name = found.Name;
        });
        await Restart(id, stop);
    }

    /// <summary>add a channel to a Teams bot, or give one a new address</summary>
    public async Task SaveHook(string id, BotHook hook, string by, CancellationToken stop)
    {
        await ChangeHooks(id, hooks => [.. hooks.Where(other => other.Name != hook.Name), hook], stop);
        Wrote(id, by, $"Saved the webhook address of {hook.Name}");
        await Restart(id, stop);
    }

    public async Task RemoveHook(string id, string name, string by, CancellationToken stop)
    {
        await ChangeHooks(id, hooks => [.. hooks.Where(hook => hook.Name != name)], stop);
        Wrote(id, by, $"Removed the channel {name}");
        await Restart(id, stop);
    }

    private async Task ChangeHooks(string id, Func<IReadOnlyList<BotHook>, IReadOnlyList<BotHook>> change, CancellationToken stop)
    {
        var bot = Get(id);
        if (bot.Platform != Teams)
        {
            throw new BotProblem("Only a Teams bot has webhook addresses.");
        }

        var hooks = change(TeamsPlatform.Read(secrets.TryDecrypt(bot.Token) ?? "[]"));
        var token = TeamsPlatform.Write(hooks);
        var found = await Check(Teams, token, stop);
        var server = found.Servers[0];
        Change(id, saved =>
        {
            saved.Token = secrets.Encrypt(token);
            saved.ServerName = server.Name;
            saved.Tell = saved.Tell.Where(line => server.Channels.Any(channel => channel.Id == line.Value)).ToDictionary();
        });
    }

    public async Task Remove(string id)
    {
        await Disconnect(id);
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Bots.RemoveAll(bot => bot.Id == id);
            file.Save(saved);
        }
    }
}
