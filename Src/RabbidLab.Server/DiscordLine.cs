using System.Globalization;
using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace RabbidLab.Server;

/// <summary>a bot's connection to Discord, and what it does there by itself: rules, welcome, honeypot and commands</summary>
public sealed partial class DiscordLine(
    string id,
    string token,
    Bots bots,
    BotHttp http,
    TimeProvider clock,
    ILogger log) : IBotLine
{
    private const string Gone = "The bot is no longer in this server.";
    private const string NoMembers = "Turn on Server Members Intent for this bot in Discord's Developer Portal, under Bot, then select Restart.";

    // the codes Discord ends a session with
    private const int TokenRefused = 4004;
    private const int IntentRefused = 4014;

    private const int LongestReason = 512;
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(100);
    private const int MostLooks = 20;

    private readonly DiscordSocketClient client = new(new DiscordSocketConfig
    {
        // no Message Content on purpose, nothing here reads what people write
        GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMembers | GatewayIntents.GuildMessages,
    });
    private bool isReady;
    private string? refused;

    public string? Problem => refused ?? (IsConnected && Server is null ? Gone : null);

    public bool Online => IsConnected && refused is null && Server is not null;

    private bool IsConnected => isReady && client.ConnectionState == ConnectionState.Connected;

    private SocketGuild? Server => ulong.TryParse(bots.Read(id, bot => bot.Server), out var server) ? client.GetGuild(server) : null;

    private SocketGuild There => Server ?? throw new BotProblem(Gone);

    private bool IsMine(SocketGuild server) => bots.Read(id, bot => bot.Server) == TextOf(server.Id);

    public async Task Start(CancellationToken stop)
    {
        client.Log += WriteToLog;
        client.Ready += OnReady;
        client.Disconnected += OnDisconnected;
        client.JoinedGuild += server => IsMine(server) ? RunInBackground(Prepare) : Task.CompletedTask;
        client.CurrentUserUpdated += (_, _) => RunInBackground(ReadPicture);
        client.MessageReceived += OnMessage;
        client.UserJoined += OnJoined;
        client.UserLeft += OnLeft;
        client.GuildMemberUpdated += OnMemberChanged;
        client.ButtonExecuted += button => RunInBackground(() => OnButton(button));
        client.SlashCommandExecuted += command => RunInBackground(() => OnCommand(command));

        try
        {
            await client.LoginAsync(TokenType.Bot, token);
            await AskForMembers();
        }
        catch (Exception e) when (DiscordPlatform.IsBadToken(e))
        {
            refused = DiscordPlatform.BadToken;
            throw;
        }
        await client.StartAsync();
    }

    // without the members intent Discord ends the connection right away
    private async Task AskForMembers()
    {
        const ApplicationFlags hasMembers = ApplicationFlags.GatewayGuildMembers | ApplicationFlags.GatewayGuildMembersLimited;
        var app = await client.GetApplicationInfoAsync();
        if ((app.Flags & hasMembers) != 0)
        {
            return;
        }

        try
        {
            await client.Rest.ModifyCurrentBotApplicationAsync(change => change.Flags = ApplicationFlags.GatewayGuildMembersLimited);
        }
        catch (HttpException e) when ((int) e.HttpCode is >= 400 and < 500)
        {
            refused = NoMembers;
            throw;
        }
    }

    private Task WriteToLog(LogMessage message)
    {
        var level = message.Severity <= LogSeverity.Error ? LogLevel.Warning : LogLevel.Debug;
        log.Log(level, message.Exception, "Discord {Source}: {Message}", message.Source, message.Message);
        return Task.CompletedTask;
    }

    // comes again after every new session
    private Task OnReady()
    {
        var isFirst = !isReady;
        isReady = true;
        refused = null;
        return isFirst ? RunInBackground(Prepare) : Task.CompletedTask;
    }

    // Discord.Net keeps trying, so say why nothing comes of it
    private Task OnDisconnected(Exception? why)
    {
        var closed = why as WebSocketClosedException ?? why?.InnerException as WebSocketClosedException;
        refused = closed?.CloseCode switch
        {
            TokenRefused => DiscordPlatform.BadToken,
            IntentRefused => NoMembers,
            _ => refused,
        };
        return Task.CompletedTask;
    }

    // at the start, and when the bot is added to its server again
    private async Task Prepare()
    {
        if (Server is not { } server)
        {
            return;
        }

        bots.Change(id, bot =>
        {
            bot.Name = client.CurrentUser.Username;
            bot.ServerName = server.Name;
        });
        await ReadPicture();

        var bot = bots.Get(id);
        if (bot.Rules is { Post: null, Text: "" })
        {
            await FindRules(server);
        }
        if (bot.Features.Contains(Bots.CommandsFeature))
        {
            await SetCommands();
        }
    }

    // Discord gives a bot without a picture one of its own
    private string PictureAddress(ushort size) =>
        client.CurrentUser.GetAvatarUrl(ImageFormat.Png, size) ?? client.CurrentUser.GetDefaultAvatarUrl();

    private async Task ReadPicture()
    {
        var from = PictureAddress(128);
        if (bots.Read(id, bot => bot.IconFrom) == from)
        {
            return;
        }

        try
        {
            var picture = Convert.ToBase64String(await http.Client.GetByteArrayAsync(from));
            bots.Change(id, bot =>
            {
                bot.Icon = $"data:image/png;base64,{picture}";
                bot.IconFrom = from;

                // the honeypot's warning shows it too, so that one is posted again
                bot.Trap.Look = 0;
            });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(e, "The bot's picture could not be read from Discord");
        }
    }

    // off the gateway's thread, Discord drops a bot that stops answering while it works
    private Task RunInBackground(Func<Task> work)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await work();
            }
            catch (Exception e)
            {
                log.LogWarning(e, "A Discord bot could not handle an event");
            }
        });
        return Task.CompletedTask;
    }

    // Discord tells the bot about its own changes a moment later
    private static async Task WaitUntil(Func<bool> isDone)
    {
        for (var looks = 0; looks < MostLooks && !isDone(); looks++)
        {
            await Task.Delay(LookAgain);
        }
    }

    // the page reads the name from there
    private Task WaitForName(ulong channel, string name) => WaitUntil(() => Server?.GetTextChannel(channel)?.Name == name);

    private static string TextOf(ulong id) => DiscordPlatform.TextOf(id);

    private static ulong NumberOf(string id) => ulong.Parse(id, CultureInfo.InvariantCulture);

    // goes in the server's audit log, with who did it
    private static RequestOptions Reason(string by, string? reason)
    {
        var text = $"{by}: {PlainText.Trimmed(reason) ?? "no reason given"}";
        return new RequestOptions { AuditLogReason = text.Length > LongestReason ? text[..LongestReason] : text };
    }

    private static string Explain(HttpException e) => e.DiscordCode switch
    {
        DiscordErrorCode.InsufficientPermissions or DiscordErrorCode.MissingPermissions =>
            "Discord refused it: the bot is missing a permission, or its role is below theirs. Move the bot's role up in Server Settings, Roles.",
        DiscordErrorCode.UnknownMessage => "That post no longer exists.",
        DiscordErrorCode.UnknownBan => "That account is not banned.",
        _ => $"Discord refused it: {e.Reason ?? e.Message}",
    };

    // run it, and say what went wrong at Discord in words for the page
    private static async Task<T> Try<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (HttpException e)
        {
            throw new BotProblem(Explain(e));
        }
        catch (Exception e) when (e is TimeoutException or HttpRequestException or TaskCanceledException)
        {
            throw new BotProblem("Discord did not answer. Try again.");
        }
    }

    private static Task Try(Func<Task> work) => Try(async () =>
    {
        await work();
        return true;
    });

    public async ValueTask DisposeAsync()
    {
        isReady = false;
        try
        {
            await client.StopAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException)
        {
            // nothing to close
        }
        await client.DisposeAsync();
    }
}
