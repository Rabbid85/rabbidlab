namespace RabbidLab.Server;

/// <summary>the notifications alerts go to</summary>
public sealed partial class Channels(
    DataFolder folder,
    SettingsStore secrets,
    IMailSender mail,
    IChannelSender sender,
    TimeProvider clock,
    Banners banners)
{
    public const string Email = "email";

    /// <summary>built in, can't be changed or deleted</summary>
    public const string Console = "console";

    private const int Most = 30;
    private const string Gone = "Notification not found. It may have been deleted.";

    public static readonly string[] Kinds = ["email", "discord", "teams", "slack", "ntfy", "webhook"];

    /// <summary>worst first</summary>
    public static readonly string[] Levels = ["critical", "warning", "info"];

    public static readonly Dictionary<string, string> KindNames = new()
    {
        ["email"] = "Email",
        ["discord"] = "Discord",
        ["teams"] = "Teams",
        ["slack"] = "Slack",
        ["ntfy"] = "ntfy",
        ["webhook"] = "Webhook",
        [Console] = "Console banner",
    };

    private readonly JsonFile<ChannelsFile> file = folder.Json<ChannelsFile>("channels.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public object View(Func<string, ChannelUse> usesOf)
    {
        // counted outside the lock, sensors take theirs and then ask us
        var views = All().Select(channel =>
        {
            var uses = usesOf(channel.Id);
            return new
            {
                channel.Id,
                channel.Kind,
                name = Label(channel),
                where = Where(channel),
                mail = channel.Mail is null ? null : Mail.View(channel.Mail),
                ready = Ready(channel),
                sensors = uses.Sensors,
                links = uses.Links,
                types = uses.Types,
                alerts = uses.Alerts,
                usedBy = uses.Names,
                channel.Level,
                channel.LastTried,
                channel.LastSent,
                channel.LastProblem,
            };
        });
        return new { channels = views.ToList() };
    }

    /// <summary>just enough to pick from</summary>
    public object Brief() => All().Select(channel => new
    {
        channel.Id,
        channel.Kind,
        name = Label(channel),
        channel.Level,
    }).ToList();

    /// <summary>the ones new sensors used to start with</summary>
    public List<string> Defaults() => [.. All().Where(channel => channel.OnForNew && Ready(channel)).Select(channel => channel.Id)];

    public bool SetLevel(string id, string level)
    {
        if (level.Length > 0 && !Levels.Contains(level))
        {
            return false;
        }

        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Channels.FirstOrDefault(channel => channel.Id == id) is not { } channel)
            {
                return false;
            }
            channel.Level = level;
            file.Save(saved);
            return true;
        }
    }

    /// <summary>the ones that get every alert of this severity</summary>
    public List<string> BySeverity(string severity)
    {
        var level = Array.IndexOf(Levels, severity);
        if (level < 0)
        {
            return [];
        }
        return [.. All().Where(channel => Array.IndexOf(Levels, channel.Level) >= level).Select(channel => channel.Id)];
    }

    public bool Known(string? id) => Find(id) is not null;

    /// <summary>it's there, and an email one has a server to send with</summary>
    public bool Ready(string id) => Find(id) is { } channel && Ready(channel);

    public string Name(string id) => Find(id) is { } channel ? Label(channel) : "Deleted notification";

    /// <summary>leaves out the deleted ones</summary>
    public List<string> NamesOf(IEnumerable<string> ids) => [.. ids.Select(Find).OfType<Channel>().Select(Label)];

    /// <summary>for reports, those only go by email</summary>
    public List<EmailNote> Emails() =>
    [
        .. All()
            .Where(channel => channel.Kind == "email")
            .Select(channel => new EmailNote(channel.Id, Label(channel), Ready(channel), [.. channel.Mail?.To ?? []])),
    ];

    public List<(string Id, string Kind, string Name, string Where)> Picks()
    {
        static string To(Channel channel) =>
            channel.Kind == "email" ? string.Join(", ", channel.Mail?.To ?? []) : KindNames.GetValueOrDefault(channel.Kind, channel.Kind);

        return [.. All().Select(channel => (channel.Id, channel.Kind, Label(channel), To(channel)))];
    }

    public (Channel? Channel, string? Problem) Add(ChannelForm form, string by)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Channels.Count >= Most)
            {
                return (null, $"{Product.Title} supports up to {Most} notifications.");
            }

            var (channel, problem) = Build(form, null, saved.Channels);
            if (channel is null)
            {
                return (null, problem);
            }
            channel.Id = Ids.New();
            channel.Added = Now;
            channel.AddedBy = by;
            saved.Channels.Add(channel);
            file.Save(saved);
            return (channel, null);
        }
    }

    public string? Change(string id, ChannelForm form)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var index = saved.Channels.FindIndex(channel => channel.Id == id);
            if (index < 0)
            {
                return Gone;
            }
            if (id == Console)
            {
                return "The console banner has nothing to change.";
            }

            var (channel, problem) = Build(form, saved.Channels[index], saved.Channels);
            if (channel is null)
            {
                return problem;
            }
            saved.Channels[index] = channel;
            file.Save(saved);
            return null;
        }
    }

    public bool Remove(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (id == Console || saved.Channels.RemoveAll(channel => channel.Id == id) == 0)
            {
                return false;
            }
            file.Save(saved);
            return true;
        }
    }

    /// <summary>what's wrong with the address, for this kind</summary>
    public static string? Check(string kind, string? url)
    {
        var isUrl = Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var address) && address.Scheme is "http" or "https";
        if (!isUrl || address!.Host.Length == 0 || url!.Length > 500)
        {
            return kind == "ntfy"
                ? "Enter the topic URL, for example https://ntfy.sh/lab-alerts."
                : "Paste the webhook URL. It starts with https://.";
        }

        return kind switch
        {
            "discord" when !IsDiscord(address!) =>
                "This is not a Discord webhook URL. In Discord, open the channel settings and select Integrations > Webhooks > New Webhook > Copy Webhook URL.",
            "slack" when !address!.Host.Equals("hooks.slack.com", StringComparison.OrdinalIgnoreCase) =>
                "This is not a Slack webhook URL. It starts with https://hooks.slack.com/.",
            "teams" when address!.Scheme != "https" =>
                "Enter the https:// URL that Teams shows when you add the Workflows webhook to a channel.",
            "ntfy" when address!.AbsolutePath.Trim('/').Length == 0 =>
                "Include the topic in the URL, for example https://ntfy.sh/lab-alerts.",
            _ => null,
        };
    }

    private static bool IsDiscord(Uri address)
    {
        // canary.discord.com is fine, evildiscord.com isn't
        var host = $".{address.Host}";
        string[] theirs = [".discord.com", ".discordapp.com"];
        return theirs.Any(one => host.EndsWith(one, StringComparison.OrdinalIgnoreCase)) && address.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal);
    }

    private static bool Ready(Channel channel) => channel.Kind != "email" || channel.Mail is not null && Mail.Ready(channel.Mail);

    private static string Label(Channel channel) =>
        channel.Name.Length > 0 ? channel.Name : KindNames.GetValueOrDefault(channel.Kind, "Notification");

    // never the whole webhook, only enough to tell two apart
    private string Where(Channel channel)
    {
        if (channel.Kind == Console)
        {
            return "Every page, until acknowledged";
        }
        if (channel.Kind == "email")
        {
            return MailWhere(channel.Mail);
        }
        return Uri.TryCreate(secrets.TryDecrypt(channel.Url), UriKind.Absolute, out var address)
            ? $"{address.Host} · …{address.OriginalString[^4..]}"
            : "Address unavailable";
    }

    private static string MailWhere(MailSettings? settings)
    {
        if (settings is null)
        {
            return "Not configured";
        }

        var to = settings.To.Count switch
        {
            0 => "no recipients",
            1 => settings.To[0],
            _ => $"{settings.To[0]} and {settings.To.Count - 1} more",
        };
        var security = settings.Security switch
        {
            "ssl" => "SSL/TLS",
            "none" => "no encryption",
            _ => "STARTTLS",
        };
        return settings.Provider switch
        {
            "m365" => $"Microsoft 365 · from {settings.From} to {to}",
            "gmail" => $"from {settings.From} to {to}",
            _ => $"{settings.Host}, port {settings.Port}, {security} · to {to}",
        };
    }

    private List<Channel> All()
    {
        lock (file.Gate)
        {
            return [.. Read().Channels];
        }
    }

    private Channel? Find(string? id)
    {
        lock (file.Gate)
        {
            return Read().Channels.FirstOrDefault(channel => channel.Id == id);
        }
    }

    private ChannelsFile Read()
    {
        var saved = file.Read();
        var isNew = saved.Channels.All(channel => channel.Id != Console);
        if (saved.MailMoved && !isNew)
        {
            return saved;
        }

        if (!saved.MailMoved)
        {
            MoveMail(saved);
        }
        if (isNew)
        {
            saved.Channels.Add(new Channel { Id = Console, Kind = Console, Name = KindNames[Console], Added = Now });
        }
        file.Save(saved);
        return saved;
    }

    // old versions had one mail server for everything, in mail.json
    private void MoveMail(ChannelsFile saved)
    {
        saved.MailMoved = true;
        var settings = folder.Json<MailSettings>("mail.json", JsonStyle.Indented).Read();
        if (!Mail.Ready(settings) || saved.Channels.Any(channel => channel.Id == Email))
        {
            return;
        }

        if (settings.Provider == "smtp" && string.Equals(settings.Host, "smtp.gmail.com", StringComparison.OrdinalIgnoreCase))
        {
            settings.Provider = "gmail";
        }
        saved.Channels.Insert(0, new Channel
        {
            Id = Email,
            Kind = "email",
            Name = "Email",
            Mail = settings,
            OnForNew = saved.EmailOnForNew,
            Added = Now,
        });
    }

    private (Channel? Channel, string? Problem) Build(ChannelForm form, Channel? old, List<Channel> all)
    {
        var kind = old?.Kind ?? form.Kind;
        if (old is null && !Kinds.Contains(kind))
        {
            return (null, "Select a notification type.");
        }

        var name = form.Name?.Trim() ?? "";
        if (WhyNotName(name, old, all) is { } problem)
        {
            return (null, problem);
        }

        var channel = old is null ? new Channel { Kind = kind! } : Copy(old);
        channel.Name = name;
        if (kind == "email")
        {
            var (settings, wrong) = Mail.Read(form.Mail ?? new MailForm(), old?.Mail, secrets);
            channel.Mail = settings;
            return settings is null ? (null, wrong) : (channel, null);
        }

        if (old is null || !string.IsNullOrWhiteSpace(form.Url))
        {
            if (Check(kind!, form.Url) is { } wrong)
            {
                return (null, wrong);
            }
            channel.Url = secrets.Encrypt(form.Url!.Trim());
        }
        return (channel, null);
    }

    private static string? WhyNotName(string name, Channel? old, List<Channel> all)
    {
        if (name.Length == 0)
        {
            return "Enter a name, such as Help desk, Ops team or Lab alerts. Sensors and links select the notification by this name.";
        }
        if (name.Length > 40)
        {
            return "Names can be up to 40 characters.";
        }
        var isTaken = all.Any(channel => channel.Id != old?.Id && Label(channel).Equals(name, StringComparison.OrdinalIgnoreCase));
        return isTaken ? $"A notification named {name} already exists. Enter a different name." : null;
    }

    private static Channel Copy(Channel channel) => new()
    {
        Id = channel.Id,
        Kind = channel.Kind,
        Name = channel.Name,
        Url = channel.Url,
        Mail = channel.Mail,
        Level = channel.Level,
        OnForNew = channel.OnForNew,
        Added = channel.Added,
        AddedBy = channel.AddedBy,
        LastTried = channel.LastTried,
        LastSent = channel.LastSent,
        LastProblem = channel.LastProblem,
    };
}
