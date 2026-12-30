using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>the bots in bots.json and their connections, BotsWorker keeps them running</summary>
public sealed partial class Bots(
    DataFolder folder,
    SettingsStore secrets,
    IEnumerable<IBotPlatform> platforms,
    TimeProvider clock,
    ILogger<Bots> log) : IAsyncDisposable
{
    public const string Discord = "discord";
    public const string Slack = "slack";
    public const string Teams = "teams";

    public const string Notify = "notify";
    public const string RulesFeature = "rules";
    public const string WelcomeFeature = "welcome";
    public const string TrapFeature = "honeypot";
    public const string PostsFeature = "posts";
    public const string CommandsFeature = "commands";

    public static readonly string[] Features =
    [
        Notify,
        RulesFeature,
        WelcomeFeature,
        TrapFeature,
        PostsFeature,
        CommandsFeature,
    ];

    /// <summary>in place of a channel: the bot makes one</summary>
    public const string NewChannel = "new";

    private readonly JsonFile<BotsFile> file = folder.Json<BotsFile>("bots.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>copies, so nothing outside changes what is saved</summary>
    public IReadOnlyList<Bot> All(Func<Bot, bool>? wanted = null)
    {
        lock (file.Gate)
        {
            return [.. file.Read().Bots.Where(bot => wanted is null || wanted(bot)).Select(Copy)];
        }
    }

    public Bot? Find(string id) => Read(id, Copy);

    public Bot Get(string id) => Find(id) ?? throw new BotProblem("This bot was removed.");

    /// <summary>one thing about a bot without copying all of it, default when it was removed</summary>
    public T? Read<T>(string id, Func<Bot, T> read)
    {
        lock (file.Gate)
        {
            return file.Read().Bots.Find(bot => bot.Id == id) is { } found ? read(found) : default;
        }
    }

    public void Change(string id, Action<Bot> change)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Bots.Find(bot => bot.Id == id) is not { } found)
            {
                return;
            }

            change(found);
            file.Save(saved);
        }
    }

    public IBotPlatform Platform(string? id) =>
        platforms.FirstOrDefault(platform => platform.Id == id) ?? throw new BotProblem("Select which bot to add.");

    private static Bot Copy(Bot bot) =>
        JsonSerializer.Deserialize<Bot>(JsonSerializer.SerializeToUtf8Bytes(bot, JsonStyle.Compact), JsonStyle.Compact)!;
}
