using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Discord;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;

namespace RabbidLab.Server;

/// <summary>A command a bot answers in Discord. Who: the permission in the server that lets someone use it, enforced here as well as by Discord.</summary>
public sealed record BotCommand(string Name, string About, GuildPermission Needs, string Who);

public sealed class DiscordPlatform(TimeProvider clock, ILogger<DiscordPlatform> log) : IBotPlatform
{
    public string Id => Bots.Discord;
    public string Name => "Discord";
    public IReadOnlyList<string> Can => Bots.Features;

    /// <summary>What a bot asks for when it is added to a server. Never Administrator.</summary>
    private const GuildPermission Needs = GuildPermission.ViewChannel | GuildPermission.SendMessages | GuildPermission.ReadMessageHistory | GuildPermission.EmbedLinks | GuildPermission.ManageMessages
        | GuildPermission.ManageChannels | GuildPermission.ManageRoles | GuildPermission.KickMembers | GuildPermission.BanMembers | GuildPermission.ModerateMembers;

    public const string BadToken = "Discord does not accept this token. Reset it in the Developer Portal, under Bot, and paste the new one.";

    public static readonly BotCommand[] Commands =
    [
        new("ban", "Bans a member and can delete their messages.", GuildPermission.BanMembers, "Members who can ban"),
        new("unban", "Lifts a ban.", GuildPermission.BanMembers, "Members who can ban"),
        new("kick", "Removes a member. They can join again.", GuildPermission.KickMembers, "Members who can kick"),
        new("timeout", "Stops a member from posting for a while.", GuildPermission.ModerateMembers, "Members who can time out"),
        new("clear", "Deletes the newest posts in a channel.", GuildPermission.ManageMessages, "Members who can manage messages"),
    ];

    public static string Invite(ulong app) => $"https://discord.com/oauth2/authorize?client_id={app}&scope=bot+applications.commands&permissions={(ulong) Needs}";

    public async Task<BotFound> Check(string token, CancellationToken stop)
    {
        using var rest = new DiscordRestClient();
        try
        {
            await rest.LoginAsync(TokenType.Bot, token);
            var app = await rest.GetApplicationInfoAsync();
            var servers = new List<BotServer>();
            foreach (var s in await rest.GetGuildsAsync())
            {
                var channels = (await s.GetTextChannelsAsync()).Where(c => c is not RestVoiceChannel).OrderBy(c => c.Position).Select(c => new BotPlace(c.Id.ToString(CultureInfo.InvariantCulture), c.Name));
                servers.Add(new BotServer(s.Id.ToString(CultureInfo.InvariantCulture), s.Name, [.. channels]));
            }
            return new BotFound(rest.CurrentUser.Username, [.. servers.OrderBy(s => s.Name)], Invite(app.Id));
        }
        catch (Exception e) when (e is ArgumentException or HttpException { HttpCode: HttpStatusCode.Unauthorized })
        {
            throw new BotProblem(BadToken);
        }
        catch (Exception e) when (e is HttpException or HttpRequestException or TimeoutException or TaskCanceledException)
        {
            throw new BotProblem($"Discord could not be reached: {e.Message}");
        }
    }

    public IBotLine Open(string bot, string token, Bots bots) => new DiscordLine(bot, token, bots, clock, log);
}

/// <summary>A bot's connection to Discord, and what it does by itself there: the rules button, welcome messages, the honeypot and its commands.</summary>
public sealed partial class DiscordLine(string id, string token, Bots bots, TimeProvider clock, ILogger log) : IBotLine
{
    public const string AgreeButton = "rules-agree";
    private const string TrapCount = "honeypot-count";

    private const string AgreeFailed = "That did not work. Please tell a member of staff.";
    private const string RulesTitle = "Server rules";
    private const string MemberRole = "Member";

    // Discord refuses an empty name or text. This character does not show.
    private const string Blank = "\u200b";
    private static readonly Color Purple = new(0x9B59FF);
    private static readonly TimeSpan AnswerShown = TimeSpan.FromSeconds(10);

    // A spam bot posts several times before the ban lands. One ban covers them all.
    private static readonly TimeSpan SameCatch = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<ulong, DateTimeOffset> caught = [];

    private static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly DiscordSocketClient client = new(new DiscordSocketConfig
    {
        // Message Content is left out on purpose: nothing here reads what people write.
        GatewayIntents = GatewayIntents.Guilds | GatewayIntents.GuildMembers | GatewayIntents.GuildMessages,
    });
    private bool ready;

    public string? Problem { get; private set; }

    public bool Online => ready && client.ConnectionState == ConnectionState.Connected && Problem is null && Server is not null;

    private SocketGuild? Server => ulong.TryParse(bots.Find(id)?.Server, out var server) ? client.GetGuild(server) : null;

    private SocketGuild There => Server ?? throw new BotProblem("The bot is no longer in this server.");

    public async Task Start(CancellationToken stop)
    {
        client.Log += m =>
        {
            log.Log(m.Severity <= LogSeverity.Error ? LogLevel.Warning : LogLevel.Debug, m.Exception, "Discord {Source}: {Message}", m.Source, m.Message);
            return Task.CompletedTask;
        };
        client.Ready += OnReady;
        client.CurrentUserUpdated += (_, _) => Apart(ReadPicture);
        client.MessageReceived += OnMessage;
        client.UserJoined += OnJoined;
        client.UserLeft += OnLeft;
        client.GuildMemberUpdated += OnMemberChanged;
        client.ButtonExecuted += b => Apart(() => OnButton(b));
        client.SlashCommandExecuted += c => Apart(() => OnCommand(c));
        try
        {
            await client.LoginAsync(TokenType.Bot, token);
            var app = await client.GetApplicationInfoAsync();
            if ((app.Flags & (ApplicationFlags.GatewayGuildMembers | ApplicationFlags.GatewayGuildMembersLimited)) == 0)
            {
                await client.Rest.ModifyCurrentBotApplicationAsync(a => a.Flags = ApplicationFlags.GatewayGuildMembersLimited);
            }
        }
        catch (Exception e) when (e is ArgumentException or HttpException { HttpCode: HttpStatusCode.Unauthorized })
        {
            Problem = DiscordPlatform.BadToken;
            throw;
        }
        catch (HttpException)
        {
            Problem = "Turn on Server Members Intent for this bot in Discord's Developer Portal, under Bot, then select Restart.";
            throw;
        }
        await client.StartAsync();
    }

    // Off the gateway's thread: Discord drops a bot that stops answering while it works.
    private Task Apart(Func<Task> work)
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

    // Comes again after every new session.
    private Task OnReady()
    {
        var first = !ready;
        ready = true;
        return !first ? Task.CompletedTask : Apart(async () =>
        {
            if (Server is not { } server)
            {
                Problem = "The bot is no longer in this server.";
                return;
            }
            bots.Change(id, b => (b.Name, b.ServerName) = (client.CurrentUser.Username, server.Name));
            await ReadPicture();
            if (bots.Get(id).Rules is { Post: null, Text: "" })
            {
                await FindRules(server);
            }
            if (bots.Get(id).Features.Contains(Bots.CommandsFeature))
            {
                await SetCommands();
            }
        });
    }

    /// <summary>The bot's picture in Discord, or the one Discord gives a bot without its own.</summary>
    private string Picture(ushort size) => client.CurrentUser.GetAvatarUrl(ImageFormat.Png, size) ?? client.CurrentUser.GetDefaultAvatarUrl();

    // Kept for the page. The honeypot's warning shows it too, so a new picture posts the warning again.
    private async Task ReadPicture()
    {
        var from = Picture(128);
        if (bots.Get(id).IconFrom == from)
        {
            return;
        }
        try
        {
            var icon = $"data:image/png;base64,{Convert.ToBase64String(await Web.GetByteArrayAsync(from))}";
            bots.Change(id, b => (b.Icon, b.IconFrom, b.Trap.Look) = (icon, from, 0));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(e, "The bot's picture could not be read from Discord");
        }
    }

    // --- What the page reads ---

    public IReadOnlyList<BotChannel> Channels()
    {
        var bot = There.CurrentUser;
        return [.. There.TextChannels.Where(c => c is not SocketThreadChannel and not SocketVoiceChannel).OrderBy(c => c.Category?.Position ?? -1).ThenBy(c => c.Position).Select(c =>
        {
            var allowed = bot.GetPermissions(c);
            var see = c.GetPermissionOverwrite(There.EveryoneRole)?.ViewChannel ?? PermValue.Inherit;
            return new BotChannel(Text(c.Id), c.Name, c.Category?.Name ?? "", see == PermValue.Allow || (see == PermValue.Inherit && There.EveryoneRole.Permissions.ViewChannel) ? "Everyone" : "Some roles",
                allowed is { ViewChannel: true, SendMessages: true, EmbedLinks: true } ? null
                    : $"The bot cannot post in #{c.Name}. In that channel's settings, under Permissions, add the bot and allow View Channel, Send Messages and Embed Links.");
        })];
    }

    public Task<IReadOnlyList<BotMember>> Members() => Asked(async () =>
    {
        await There.DownloadUsersAsync();
        return (IReadOnlyList<BotMember>) [.. There.Users.Select(m => new BotMember(Text(m.Id), m.DisplayName, m.Username, [.. m.Roles.Where(r => !r.IsEveryone).OrderByDescending(r => r.Position).Select(r => r.Name)],
            m.JoinedAt?.UtcDateTime, m.IsBot, m.TimedOutUntil is { } until && until > clock.GetUtcNow() ? until.UtcDateTime : null, Untouchable(m)))];
    });

    public IReadOnlyList<BotRole> Roles() => [.. There.Roles.Where(r => !r.IsEveryone).OrderByDescending(r => r.Position).Select(r => new BotRole(Text(r.Id), r.Name))];

    // --- Posts ---

    private SocketTextChannel Channel(string channel)
    {
        var there = (ulong.TryParse(channel, out var c) ? There.GetTextChannel(c) : null) ?? throw new BotProblem("That channel no longer exists.");
        return Channels().FirstOrDefault(x => x.Id == channel)?.Why is { } why ? throw new BotProblem(why) : there;
    }

    private static Embed Card(BotMessage m) => new EmbedBuilder().WithTitle(m.Title.Length switch { 0 => null, > 256 => m.Title[..255] + "…", _ => m.Title }).WithDescription(m.Text.Length > 4000 ? m.Text[..4000] + "…" : m.Text)
        .WithColor(m.Tone switch { "ok" => new Color(0x3DDC97), "bad" => new Color(0xED5565), "warn" => new Color(0xF0B455), _ => Purple }).Build();

    public Task<string> Post(string channel, BotMessage message) => Asked(async () => Text((await Channel(channel).SendMessageAsync(embed: Card(message), allowedMentions: AllowedMentions.None)).Id));

    public Task Edit(string channel, string post, BotMessage message) => Asked(async () =>
    {
        await Channel(channel).ModifyMessageAsync(ulong.Parse(post, CultureInfo.InvariantCulture), m => m.Embed = Card(message));
        return true;
    });

    public Task Delete(string channel, string post) => Asked(async () =>
    {
        try
        {
            await Channel(channel).DeleteMessageAsync(ulong.Parse(post, CultureInfo.InvariantCulture));
        }
        catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            // Deleted in Discord already.
        }
        return true;
    });

    public Task<string> NewChannel(string name, string by) => Asked(async () => Text((await There.CreateTextChannelAsync(name, options: Reason(by, "New channel"))).Id));

    // --- Rules ---

    // The rules this bot already posted, from before it was added here: kept instead of posted twice.
    private async Task FindRules(SocketGuild server)
    {
        foreach (var channel in server.TextChannels.Where(c => c.Id == server.RulesChannel?.Id || c.Name.Contains("rules", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var posts = await channel.GetMessagesAsync(50).FlattenAsync();
                if (posts.FirstOrDefault(p => p.Author.Id == client.CurrentUser.Id && p.Embeds.Any(e => e.Title == RulesTitle)) is not { } post)
                {
                    continue;
                }
                var card = post.Embeds.First(e => e.Title == RulesTitle);
                string Named(string words) => BotRules.NameChannels(words, c => server.GetChannel(ulong.Parse(c, CultureInfo.InvariantCulture))?.Name);
                // Before 1.1.599 every rule was a field of its own.
                var rules = card.Fields.Length == 0 ? BotRules.Read(Named(card.Description ?? "")) : card.Fields.Select(f => new BotRule(f.Name == Blank ? "" : f.Name, f.Value == Blank ? "" : Named(f.Value)));
                var agree = post.Components.Count > 0;
                var role = agree ? server.Roles.FirstOrDefault(r => r.Name == MemberRole) : null;
                bots.Change(id, b =>
                {
                    (b.Rules.Channel, b.Rules.Post, b.Rules.Text, b.Rules.Agree, b.Rules.Role) = (Text(channel.Id), Text(post.Id), BotRules.Write(rules), agree && role is not null, role is null ? null : Text(role.Id));
                    if (!b.Features.Contains(Bots.RulesFeature))
                    {
                        b.Features.Add(Bots.RulesFeature);
                    }
                });
                bots.Wrote(id, Product.Title, $"Found the rules it already posted in #{channel.Name}");
                return;
            }
            catch (HttpException)
            {
                // Not a channel it can read.
            }
        }
    }

    public Task SaveRules(string channel, string text, bool agree, string by) => Asked(async () =>
    {
        var server = There;
        var names = server.TextChannels.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => Text(g.First().Id));
        var rules = BotRules.Read(text).Select(r => r with { Text = BotRules.LinkChannels(r.Text, names) }).ToList();
        if (BotRules.Problem(rules) is { } problem)
        {
            throw new BotProblem(problem);
        }
        var to = Channel(channel);
        var now = bots.Get(id).Rules;
        if (agree != now.Agree)
        {
            if (!server.CurrentUser.GuildPermissions.ManageRoles)
            {
                throw new BotProblem("The bot needs the Manage Roles permission for New members must agree. Add it in Server Settings, Roles.");
            }
            // Then something else already decides who gets in, and giving everybody the role would let them all through.
            if (agree && !server.EveryoneRole.Permissions.ViewChannel)
            {
                throw new BotProblem("This server already hides its channels from @everyone. Turn View Channels on for @everyone in Server Settings, Roles, then save again.");
            }
        }
        // Not as fields: only the text of an embed is sure to show headings and lists.
        var card = new EmbedBuilder().WithTitle(RulesTitle).WithColor(Purple).WithDescription(BotRules.Post(rules)).WithFooter($"Last changed {clock.GetLocalNow().ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"))}");
        var button = agree ? new ComponentBuilder().WithButton("I agree", AgreeButton, ButtonStyle.Success).Build() : new ComponentBuilder().Build();
        var old = now is { Channel: { } c, Post: { } p } && server.GetTextChannel(ulong.Parse(c, CultureInfo.InvariantCulture)) is { } at ? await at.GetMessageAsync(ulong.Parse(p, CultureInfo.InvariantCulture)) : null;
        string post;
        if (old is not null && old.Channel.Id == to.Id)
        {
            await to.ModifyMessageAsync(old.Id, m => (m.Embed, m.Components) = (card.Build(), button));
            post = Text(old.Id);
        }
        else
        {
            post = Text((await to.SendMessageAsync(embed: card.Build(), components: agree ? button : null)).Id);
            if (old is not null)
            {
                await old.DeleteAsync();
            }
        }
        bots.Change(id, b => (b.Rules.Channel, b.Rules.Post, b.Rules.Text) = (channel, post, text));
        if (agree && !now.Agree)
        {
            await StartAgreeing(server, to, Reason(by, "Members must agree to the rules"));
        }
        else if (agree)
        {
            await OpenToAll(to, Reason(by, "Rules"));
        }
        else if (now.Agree)
        {
            await OpenAgain(server, Reason(by, "Members no longer have to agree"));
        }
        bots.Wrote(id, by, old is null ? $"Rules posted in #{to.Name}" : "Rules changed");
        return true;
    });

    public Task StopAgreeing(string by) => Asked(async () =>
    {
        var now = bots.Get(id).Rules;
        await OpenAgain(There, Reason(by, "Members no longer have to agree"));
        if (now is { Channel: { } c, Post: { } p } && There.GetTextChannel(ulong.Parse(c, CultureInfo.InvariantCulture)) is { } at)
        {
            try
            {
                await at.ModifyMessageAsync(ulong.Parse(p, CultureInfo.InvariantCulture), m => m.Components = new ComponentBuilder().Build());
            }
            catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMessage)
            {
                // Somebody deleted the post.
            }
        }
        return true;
    });

    // Closes the server to whoever has not agreed. Everybody who is already in it gets the role first, so nobody loses a channel.
    private async Task StartAgreeing(SocketGuild server, SocketTextChannel rules, RequestOptions reason)
    {
        var role = await RoleFor(server, reason);
        foreach (var member in await server.GetUsersAsync().FlattenAsync())
        {
            if (member.RoleIds.Contains(role))
            {
                continue;
            }
            try
            {
                await member.AddRoleAsync(role, reason);
            }
            catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMember)
            {
                // Left the server since the list was read.
            }
        }
        await OpenToAll(rules, reason);

        // A channel that names @everyone itself would stay open to new people.
        var open = server.Channels.Where(c => c is not SocketThreadChannel && c.Id != rules.Id && c.GetPermissionOverwrite(server.EveryoneRole)?.ViewChannel == PermValue.Allow).ToList();
        bots.Change(id, b => b.Rules.Opened = [.. b.Rules.Opened.Union(open.Select(c => Text(c.Id)))]);
        foreach (var channel in open)
        {
            await SetView(channel, PermValue.Inherit, reason);
        }
        await SetView(server.EveryoneRole, false, reason);
        bots.Change(id, b => b.Rules.Agree = true);
    }

    private async Task OpenAgain(SocketGuild server, RequestOptions reason)
    {
        await SetView(server.EveryoneRole, true, reason);
        foreach (var opened in bots.Get(id).Rules.Opened)
        {
            if (server.GetChannel(ulong.Parse(opened, CultureInfo.InvariantCulture)) is { } channel)
            {
                await SetView(channel, PermValue.Allow, reason);
            }
        }
        bots.Change(id, b => (b.Rules.Agree, b.Rules.Opened) = (false, []));
    }

    // Everyone can read this channel, and only the bot and staff can post in it.
    private static async Task OpenToAll(SocketTextChannel channel, RequestOptions reason)
    {
        var bot = channel.Guild.CurrentUser;
        await channel.AddPermissionOverwriteAsync(bot, (channel.GetPermissionOverwrite(bot) ?? OverwritePermissions.InheritAll).Modify(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, embedLinks: PermValue.Allow), reason);
        var everyone = channel.Guild.EveryoneRole;
        await channel.AddPermissionOverwriteAsync(everyone, (channel.GetPermissionOverwrite(everyone) ?? OverwritePermissions.InheritAll).Modify(viewChannel: PermValue.Allow, readMessageHistory: PermValue.Allow, sendMessages: PermValue.Deny), reason);
    }

    private async Task<ulong> RoleFor(SocketGuild server, RequestOptions reason)
    {
        if (ulong.TryParse(bots.Get(id).Rules.Role, out var known) && server.GetRole(known) is { } there)
        {
            await SetView(there, true, reason);
            return known;
        }
        var made = await server.CreateRoleAsync(MemberRole, new GuildPermissions(viewChannel: true), isHoisted: false, isMentionable: false, options: reason);
        bots.Change(id, b => b.Rules.Role = Text(made.Id));
        return made.Id;
    }

    private static async Task SetView(SocketRole role, bool view, RequestOptions reason)
    {
        if (role.Permissions.ViewChannel != view)
        {
            await role.ModifyAsync(r => r.Permissions = role.Permissions.Modify(viewChannel: view), reason);
        }
    }

    private static Task SetView(SocketGuildChannel channel, PermValue view, RequestOptions reason)
    {
        var everyone = channel.Guild.EveryoneRole;
        return channel.AddPermissionOverwriteAsync(everyone, (channel.GetPermissionOverwrite(everyone) ?? OverwritePermissions.InheritAll).Modify(viewChannel: view), reason);
    }

    private async Task OnButton(SocketMessageComponent button)
    {
        if (button.Data.CustomId == TrapCount && bots.Find(id)?.Trap is { } trap)
        {
            await button.DeferAsync(ephemeral: true);
            await Answer(button, $"Spam bots caught by this channel: {trap.Caught}. Do not send a message here.");
            return;
        }
        if (button.Data.CustomId != AgreeButton || button.User is not SocketGuildUser member || !Mine(member.Guild))
        {
            return;
        }
        await button.DeferAsync(ephemeral: true);
        var text = await Agree(member, button.Message.Id);
        if (text == AgreeFailed)
        {
            await button.FollowupAsync(text, ephemeral: true);
            return;
        }
        await Answer(button, text);
    }

    // Only whoever selected the button sees it, and it deletes itself. Discord counts the time down.
    private async Task Answer(SocketMessageComponent button, string text)
    {
        var answer = await button.FollowupAsync($"{text}\n-# Deletes {TimestampTag.FormatFromDateTimeOffset(clock.GetUtcNow() + AnswerShown, TimestampTagStyles.Relative)}", ephemeral: true, allowedMentions: AllowedMentions.None);
        await Task.Delay(AnswerShown);
        try
        {
            await answer.DeleteAsync();
        }
        catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            // Dismissed already.
        }
    }

    private async Task<string> Agree(SocketGuildUser member, ulong post)
    {
        var now = bots.Get(id).Rules;
        if (!now.Agree || now.Post != Text(post) || !ulong.TryParse(now.Role, out var role))
        {
            return "This button is no longer used.";
        }
        if (member.Roles.Any(r => r.Id == role))
        {
            return "You have already agreed.";
        }
        if (!await GiveMember(member, role, "Agreed to the rules"))
        {
            return AgreeFailed;
        }
        bots.Wrote(id, member.DisplayName, "Agreed to the rules", OfAgree(member));
        _ = Apart(() => Greet(BotWelcome.Agree, member.Guild, member));
        var start = member.Guild.TextChannels.FirstOrDefault(c => c.Name == "general");
        return $"Thanks. You have the {MentionUtils.MentionRole(role)} role now, and the other channels are open.{(start is null ? "" : $" Start in {start.Mention}.")}";
    }

    private Task OnJoined(SocketGuildUser member)
    {
        if (!Mine(member.Guild))
        {
            return Task.CompletedTask;
        }
        if (!member.IsBot)
        {
            return Apart(() => Greet(BotWelcome.Join, member.Guild, member));
        }
        // Other bots cannot select the button, and only staff can add one.
        var agreed = bots.Find(id)?.Rules is { Agree: true } rules && ulong.TryParse(rules.Role, out var role) ? role : 0;
        return agreed == 0 ? Task.CompletedTask : Apart(() => GiveMember(member, agreed, "A bot, so it cannot agree to the rules itself"));
    }

    private async Task<bool> GiveMember(SocketGuildUser member, ulong role, string why)
    {
        try
        {
            await member.AddRoleAsync(role, new RequestOptions { AuditLogReason = why });
            return true;
        }
        catch (HttpException e)
        {
            string Said(string name) => $"The {MemberRole} role could not be given to {name}";
            bots.Failed(id, Said(member.DisplayName), Explain(e), Said(Format.Sanitize(member.DisplayName)));
            return false;
        }
    }

    // --- Honeypot ---

    public Task<(string Channel, string Post)> ShowTrap(BotTrap trap, string? name, string by) => Asked(async () =>
    {
        var server = There;
        var reason = Reason(by, "Honeypot");
        var warning = Warning(trap, Picture(256));
        if (trap.Channel is null)
        {
            var made = await server.CreateTextChannelAsync(name!, c =>
            {
                // At the top, where spam bots start. While members have to agree to the rules, it is hidden until they have, like every other channel.
                c.Position = 0;
                c.PermissionOverwrites = new List<Overwrite>
                {
                    new(server.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(viewChannel: bots.Get(id).Rules.Agree ? PermValue.Inherit : PermValue.Allow, sendMessages: PermValue.Allow)),
                };
            }, reason);
            try
            {
                var first = await made.SendMessageAsync(components: warning, allowedMentions: AllowedMentions.None);
                await Named(made.Id, name!);
                return (Text(made.Id), Text(first.Id));
            }
            catch (HttpException)
            {
                await made.DeleteAsync(reason);
                throw;
            }
        }
        var to = Channel(trap.Channel);
        if (name is not null)
        {
            reason.RetryMode = RetryMode.AlwaysFail;
            try
            {
                await to.ModifyAsync(c => c.Name = name, reason);
            }
            catch (RateLimitedException)
            {
                throw new BotProblem("Discord only lets a channel be renamed twice in 10 minutes. Try again in a few minutes.");
            }
            await Named(to.Id, name);
        }
        if (trap.Post is { } post && await to.GetMessageAsync(ulong.Parse(post, CultureInfo.InvariantCulture)) is { } there)
        {
            if (there.Flags?.HasFlag(MessageFlags.ComponentsV2) == true)
            {
                await to.ModifyMessageAsync(there.Id, m => (m.Components, m.AllowedMentions) = (warning, AllowedMentions.None));
                return (trap.Channel, post);
            }
            await there.DeleteAsync(); // a warning from before 1.1.591, which cannot become one of these
        }
        return (trap.Channel, Text((await to.SendMessageAsync(components: warning, allowedMentions: AllowedMentions.None)).Id));
    });

    /// <summary>The warning: a title, what happens and how many it caught, with the bot's own picture at the right.</summary>
    public static MessageComponent Warning(BotTrap trap, string picture) => new ComponentBuilderV2(new ContainerBuilder()
        .AddComponent(new SectionBuilder().WithAccessory(new ThumbnailBuilder(new UnfurledMediaItemProperties(picture))).AddComponent(new TextDisplayBuilder($"## {trap.Title}\n{trap.Text}")))
        .AddComponent(new ActionRowBuilder().WithButton(Count(trap), TrapCount, ButtonStyle.Secondary))).Build();

    private static string Count(BotTrap trap) => $"{(trap.Act == BotTrap.Kick ? "Kicks" : "Bans")}: {trap.Caught}";

    // Discord tells the bot about a new name a moment later. The page reads the name from there.
    private async Task Named(ulong channel, string name)
    {
        for (var i = 0; i < 20 && Server?.GetTextChannel(channel)?.Name != name; i++)
        {
            await Task.Delay(100);
        }
    }

    /// <summary>Staff who can already ban or delete messages are left alone, so a slip doesn't lock them out.</summary>
    public static bool IsStaff(GuildPermissions p) => p.Administrator || p.BanMembers || p.ManageMessages || p.ManageGuild;

    public static bool IsTrapped(Bot bot, ulong channel, ulong? parent) => bot.Features.Contains(Bots.TrapFeature) && ulong.TryParse(bot.Trap.Channel, out var trap) && (channel == trap || parent == trap);

    /// <summary>Whether the Never banned list has this member, or a role they have.</summary>
    public static bool IsSpared(BotTrap trap, ulong member, IEnumerable<ulong> roles) => trap.Spared.Any(s => ulong.TryParse(s.Id, out var on) && (s.Role ? roles.Contains(on) : on == member));

    private Task OnMessage(SocketMessage message) => message is SocketUserMessage { Source: MessageSource.User, Author: SocketGuildUser member } post && Mine(member.Guild)
        && bots.Find(id) is { } bot && IsTrapped(bot, post.Channel.Id, (post.Channel as SocketThreadChannel)?.ParentChannel.Id) ? Apart(() => Catch(bot, member, post)) : Task.CompletedTask;

    private async Task Catch(Bot bot, SocketGuildUser member, SocketUserMessage post)
    {
        var now = clock.GetUtcNow();
        foreach (var old in caught.Where(c => now - c.Value > SameCatch))
        {
            caught.TryRemove(old);
        }
        if (!caught.TryAdd(member.Id, now))
        {
            return;
        }
        if (member.Id == member.Guild.OwnerId || IsStaff(member.GuildPermissions))
        {
            bots.Wrote(id, member.DisplayName, "Posted in the honeypot, and was left alone as staff",
                OfCatch(member, "was left alone", ", and is staff", "warn"));
            return;
        }
        if (IsSpared(bot.Trap, member.Id, member.Roles.Select(r => r.Id)))
        {
            bots.Wrote(id, member.DisplayName, "Posted in the honeypot, and was left alone because of the Never banned list",
                OfCatch(member, "was left alone", ", and is on the Never banned list", "warn"));
            return;
        }
        var reason = new RequestOptions { AuditLogReason = "Posted in the honeypot channel" };
        try
        {
            await member.Guild.BanUserAsync(member, (uint) TimeSpan.FromHours(bot.Trap.Hours).TotalSeconds, reason);
            if (bot.Trap.Act == BotTrap.Kick)
            {
                // Discord only deletes messages with a ban, so a kick here is a ban that is lifted at once.
                await member.Guild.RemoveBanAsync(member.Id, reason);
            }
            bots.Change(id, b => b.Trap.Caught++);
            var ended = bot.Trap.Act == BotTrap.Kick ? "was kicked" : "was banned";
            bots.Wrote(id, member.DisplayName, $"Posted in the honeypot and {ended}", OfCatch(member, ended, "", "bad"));
            if (bots.Get(id).Trap is { Post: not null } trap)
            {
                var (_, shown) = await ShowTrap(trap, null, Product.Title);
                bots.Change(id, b => b.Trap.Post = shown);
            }
        }
        catch (HttpException e)
        {
            const string stays = "posted in the honeypot and could not be removed";
            bots.Failed(id, $"{member.DisplayName} {stays}", Explain(e), $"{Format.Sanitize(member.DisplayName)} {stays}");
            await post.DeleteAsync();
        }
    }

    // --- Members and commands ---

    public Task<string> Act(string member, BotAct act, string by) => Asked(async () =>
    {
        var who = (ulong.TryParse(member, out var m) ? There.GetUser(m) : null) ?? throw new BotProblem("That member is no longer in the server.");
        return await Act(who, act, by);
    });

    private async Task<string> Act(SocketGuildUser who, BotAct act, string by)
    {
        if (Untouchable(who) is { } why)
        {
            throw new BotProblem(why);
        }
        var reason = Reason(by, act.Reason);
        switch (act.What)
        {
            case "ban":
                await who.Guild.BanUserAsync(who, (uint) TimeSpan.FromHours(Math.Clamp(act.Hours, 0, 168)).TotalSeconds, reason);
                break;
            case "kick":
                await who.KickAsync(options: reason);
                break;
            case "timeout" when act.Minutes > 0:
                await who.SetTimeOutAsync(TimeSpan.FromMinutes(Math.Min(act.Minutes, 40320)), reason);
                break;
            case "timeout":
                await who.RemoveTimeOutAsync(reason);
                break;
            default:
                throw new BotProblem("Select what to do.");
        }
        var (did, ended, tone) = act switch
        {
            { What: "ban" } => ("Banned", "was banned", "bad"),
            { What: "kick" } => ("Kicked", "was kicked", "bad"),
            { Minutes: > 0 } => ("Timed out", "was timed out", "warn"),
            _ => ("Lifted the timeout of", "is no longer timed out", "ok"),
        };
        var given = string.IsNullOrWhiteSpace(act.Reason) ? "" : $": {act.Reason.Trim()}";
        return bots.Wrote(id, by, $"{did} {who.DisplayName}{given}", OfModeration(who.DisplayName, ended, by, act.Reason, tone));
    }

    // Why Discord would refuse to remove this member, or null.
    private static string? Untouchable(SocketGuildUser m)
    {
        var bot = m.Guild.CurrentUser;
        return m.Id == bot.Id ? "This is the bot itself."
            : m.Id == m.Guild.OwnerId ? "This is the owner of the server. Discord does not allow it."
            : m.Hierarchy >= bot.Hierarchy ? $"{m.DisplayName} has a role that is not below the bot's. Move the bot's role up in Server Settings, Roles." : null;
    }

    /// <summary>Why this caller can't do it to this member, or null: Discord's own rule, that nobody acts on a role at or above theirs.</summary>
    public static string? Outranked(ulong caller, int callerRank, ulong owner, int targetRank) => caller == owner || callerRank > targetRank ? null : "Their role is not below yours.";

    public Task SetCommands() => Asked(async () =>
    {
        var bot = bots.Get(id);
        var on = bot.Features.Contains(Bots.CommandsFeature) ? DiscordPlatform.Commands.Where(c => !bot.CommandsOff.Contains(c.Name)).Select(Built).ToArray<ApplicationCommandProperties>() : [];
        await There.BulkOverwriteApplicationCommandAsync(on);
        if (on.Length > 0)
        {
            // Commands this bot registered somewhere else would be listed twice, and nothing would answer them.
            await client.BulkOverwriteGlobalApplicationCommandsAsync([]);
        }
        return true;
    });

    private static SlashCommandProperties Built(BotCommand c)
    {
        var made = new SlashCommandBuilder().WithName(c.Name).WithDescription(c.About).WithDefaultMemberPermissions(c.Needs);
        if (c.Name == "clear")
        {
            return made.AddOption(new SlashCommandOptionBuilder().WithName("count").WithDescription("How many, up to 100").WithType(ApplicationCommandOptionType.Integer).WithRequired(true).WithMinValue(1).WithMaxValue(100)).Build();
        }
        made.AddOption("user", ApplicationCommandOptionType.User, c.Name is "ban" or "unban" ? "The member, or the ID of any account" : "The member", isRequired: true);
        if (c.Name == "timeout")
        {
            made.AddOption(Choices("length", "How long", required: true, ("Remove the timeout", 0), ("5 minutes", 5), ("1 hour", 60), ("1 day", 1440), ("1 week", 10080), ("28 days", 40320)));
        }
        made.AddOption(new SlashCommandOptionBuilder().WithName("reason").WithDescription("Goes in the server's audit log").WithType(ApplicationCommandOptionType.String).WithRequired(false).WithMaxLength(400));
        if (c.Name == "ban")
        {
            made.AddOption(Choices("delete-messages", "Delete what they wrote in this time", required: false, ("None", 0), ("Last hour", 1), ("Last 24 hours", 24), ("Last 7 days", 168)));
        }
        return made.Build();
    }

    private static SlashCommandOptionBuilder Choices(string name, string about, bool required, params (string Name, int Value)[] all)
    {
        var o = new SlashCommandOptionBuilder().WithName(name).WithDescription(about).WithType(ApplicationCommandOptionType.Integer).WithRequired(required);
        foreach (var (text, value) in all)
        {
            o.AddChoice(text, value);
        }
        return o;
    }

    private async Task OnCommand(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: true);
        string answer;
        try
        {
            answer = await Run(command);
        }
        catch (BotProblem e)
        {
            answer = e.Message;
        }
        catch (HttpException e)
        {
            answer = Explain(e);
        }
        await command.FollowupAsync(answer, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private async Task<string> Run(SocketSlashCommand command)
    {
        var bot = bots.Get(id);
        if (command.User is not SocketGuildUser caller || !Mine(caller.Guild) || DiscordPlatform.Commands.FirstOrDefault(c => c.Name == command.CommandName) is not { } known
            || !bot.Features.Contains(Bots.CommandsFeature) || bot.CommandsOff.Contains(known.Name))
        {
            return "This command is turned off.";
        }
        if (!caller.GuildPermissions.Has(known.Needs))
        {
            return "You do not have the permission for this in the server.";
        }
        object? Option(string name) => command.Data.Options.FirstOrDefault(o => o.Name == name)?.Value;
        int Number(string name) => Option(name) is long n ? (int) n : 0;
        if (known.Name == "clear")
        {
            return await Clear(command, caller, Number("count"));
        }
        var user = (IUser) Option("user")!;
        var reason = Option("reason") as string;
        if (known.Name == "unban")
        {
            await caller.Guild.RemoveBanAsync(user, Reason(caller.DisplayName, reason));
            bots.Wrote(id, caller.DisplayName, $"Lifted the ban of {user.Username}",
                OfModeration(user.Username, "is no longer banned", caller.DisplayName, reason, "ok"));
            return $"The ban of {Format.Sanitize(user.Username)} was lifted.";
        }
        var hours = Number("delete-messages");
        if (caller.Guild.GetUser(user.Id) is not { } member)
        {
            if (known.Name != "ban")
            {
                return "That account is not in this server.";
            }
            await caller.Guild.BanUserAsync(user, (uint) TimeSpan.FromHours(hours).TotalSeconds, Reason(caller.DisplayName, reason));
            bots.Wrote(id, caller.DisplayName, $"Banned {user.Username}, who was not in the server",
                OfModeration(user.Username, "was banned", caller.DisplayName, reason, "bad"));
            return $"{Format.Sanitize(user.Username)} was banned.";
        }
        if (Outranked(caller.Id, caller.Hierarchy, caller.Guild.OwnerId, member.Hierarchy) is { } no)
        {
            return no;
        }
        var minutes = Number("length");
        await Act(member, new BotAct(known.Name, reason, minutes, hours), caller.DisplayName);
        return $"{Format.Sanitize(member.DisplayName)} {known.Name switch { "ban" => "was banned", "kick" => "was kicked", _ => minutes > 0 ? "is timed out" : "is no longer timed out" }}.";
    }

    private async Task<string> Clear(SocketSlashCommand command, SocketGuildUser caller, int count)
    {
        if (command.Channel is not SocketTextChannel channel)
        {
            return "This works in a text channel.";
        }
        if (!caller.GetPermissions(channel).ManageMessages)
        {
            return "You do not have the permission for this in this channel.";
        }
        // Discord deletes in bulk only what is less than two weeks old.
        var going = (await channel.GetMessagesAsync(count).FlattenAsync()).Where(m => clock.GetUtcNow() - m.Timestamp < TimeSpan.FromDays(13.9)).ToList();
        if (going.Count == 0)
        {
            return "Nothing to delete. Posts older than two weeks have to be deleted one at a time.";
        }
        await channel.DeleteMessagesAsync(going, Reason(caller.DisplayName, "Clear posts"));
        bots.Wrote(id, caller.DisplayName, $"Deleted {going.Count} posts in #{channel.Name}",
            OfClear(going.Count, caller.DisplayName, channel.Name));
        return $"Posts deleted: {going.Count}.";
    }

    // --- Shared ---

    private bool Mine(SocketGuild server) => bots.Find(id)?.Server == Text(server.Id);

    private static string Text(ulong number) => number.ToString(CultureInfo.InvariantCulture);

    // The reason for the server's audit log, with who did it.
    private static RequestOptions Reason(string by, string? reason)
    {
        var text = $"{by}: {(string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason.Trim())}";
        return new RequestOptions { AuditLogReason = text.Length > 512 ? text[..512] : text };
    }

    private static string Explain(HttpException e) => e.DiscordCode switch
    {
        DiscordErrorCode.InsufficientPermissions or DiscordErrorCode.MissingPermissions => "Discord refused it: the bot is missing a permission, or its role is below theirs. Move the bot's role up in Server Settings, Roles.",
        DiscordErrorCode.UnknownMessage => "That post no longer exists.",
        DiscordErrorCode.UnknownBan => "That account is not banned.",
        _ => $"Discord refused it: {e.Reason ?? e.Message}",
    };

    private static async Task<T> Asked<T>(Func<Task<T>> work)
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

    public async ValueTask DisposeAsync()
    {
        ready = false;
        try
        {
            await client.StopAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException)
        {
            // Nothing to close.
        }
        await client.DisposeAsync();
    }
}
