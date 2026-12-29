using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what an alert looks like in each app</summary>
public static partial class ChannelCards
{
    // a computer named @everyone shouldn't ping the whole channel
    private static readonly object NoPings = new { parse = Array.Empty<string>() };

    private static string SentBy => $"Sent by {Product.Lab}";

    /// <summary>discord's new layout, the numbers are their component types</summary>
    public static object Discord(AlertCard card)
    {
        var parts = new List<object>
        {
            new { type = 12, items = new[] { new { media = new { url = Banner(card.Banner) }, description = card.Title } } },
            new { type = 10, content = Cut($"## {Plain(card.Title)}\n{DiscordLine(card)}", 1500) },
        };
        if (HasSections(card))
        {
            parts.Add(new { type = 14, divider = true, spacing = 1 });
            parts.Add(new { type = 10, content = Cut(MarkedSections(card, "**", "- "), 2200) });
        }
        parts.Add(new { type = 10, content = Cut($"-# {Plain(card.Footer)}", 200) });

        return new
        {
            username = Product.Lab,
            allowed_mentions = NoPings,
            flags = 32768,
            components = new object[]
            {
                new { type = 17, accent_color = CardColor(card.Banner), components = parts },
            },
        };
    }

    public static object Body(string kind, MailNote note)
    {
        return (kind, note.Card) switch
        {
            ("discord", { } card) => DiscordEmbed(card),
            ("discord", _) => DiscordFacts(note),
            ("slack", { } card) => SlackCard(card),
            ("slack", _) => SlackFacts(note),
            ("teams", { } card) => TeamsCard(card),
            ("teams", _) => TeamsFacts(note),
            _ => Webhook(note),
        };
    }

    public static object Ntfy(string topic, MailNote note)
    {
        var card = note.Card;
        var text = card is null
            ? string.Join("\n", FactsOf(note).Select(fact => $"{fact.Label}: {fact.Value}"))
            : $"{card.LineWithTime()}\n\n{Sections(card)}".Trim();
        var tag = (card?.Banner ?? note.Tone) switch
        {
            "down" or "many" => "rotating_light",
            "up" => "white_check_mark",
            "warn" => "warning",
            _ => "bell",
        };

        return new
        {
            topic,
            title = card?.Title ?? note.Subject,
            message = text,
            priority = note.Tone == "down" ? 4 : 3,
            tags = new[] { tag },
            attach = card is null ? null : Banner(card.Banner),
            filename = card is null ? null : $"{card.Banner}.png",
        };
    }

    private static object DiscordEmbed(AlertCard card) => new
    {
        username = Product.Lab,
        allowed_mentions = NoPings,
        embeds = new[]
        {
            new
            {
                title = Cut(card.Title, 250),
                description = Cut($"{DiscordLine(card)}\n\n{MarkedSections(card, "**", "- ")}".Trim(), 4000),
                color = CardColor(card.Banner),
                image = new { url = Banner(card.Banner) },
                footer = new { text = Cut(card.Footer, 200) },
            },
        },
    };

    private static object DiscordFacts(MailNote note) => new
    {
        username = Product.Lab,
        allowed_mentions = NoPings,
        embeds = new[]
        {
            new
            {
                title = Cut(note.Subject, 250),
                color = ToneColor(note.Tone),
                fields = FactsOf(note)
                    .Take(20)
                    .Select(fact => new { name = Cut(fact.Label, 250), value = Cut(fact.Value, 1000), inline = false })
                    .ToArray(),
                footer = new { text = SentBy },
                timestamp = DateTime.UtcNow.ToString("o"),
            },
        },
    };

    private static object SlackCard(AlertCard card)
    {
        var blocks = new List<object>
        {
            new { type = "image", image_url = Banner(card.Banner), alt_text = card.Title },
            new { type = "header", text = new { type = "plain_text", text = Cut(card.Title, 150) } },
            new { type = "section", text = SlackText(Slack(card.LineWithTime()), 2900) },
        };
        if (HasSections(card))
        {
            blocks.Add(new { type = "divider" });
            blocks.Add(new { type = "section", text = SlackText(Slack(MarkedSections(card, "*", "• ")), 2900) });
        }
        blocks.Add(new { type = "context", elements = new[] { SlackText(Slack(card.Footer), 300) } });
        return new { text = card.Title, blocks };
    }

    private static object SlackFacts(MailNote note)
    {
        var fields = FactsOf(note).Take(10).Select(fact => SlackText($"*{Slack(fact.Label)}*\n{Slack(fact.Value)}", 2000));
        return new
        {
            text = note.Subject,
            blocks = new object[]
            {
                new { type = "header", text = new { type = "plain_text", text = Cut(note.Subject, 150) } },
                new { type = "section", fields = fields.ToArray() },
                new { type = "context", elements = new[] { SlackText(SentBy, 300) } },
            },
        };
    }

    private static object SlackText(string text, int most) => new { type = "mrkdwn", text = Cut(text, most) };

    private static object TeamsCard(AlertCard card)
    {
        var body = new List<object>
        {
            new { type = "Image", url = Banner(card.Banner), size = "Stretch", altText = card.Title },
            new { type = "TextBlock", text = card.Title, weight = "Bolder", size = "Large", wrap = true },
            new { type = "TextBlock", text = card.LineWithTime(), wrap = true, spacing = "Small" },
        };
        var isFirst = true;
        foreach (var section in SectionsOf(card))
        {
            var items = string.Join("\r", section.Items.Select(item => $"- {item}"));
            body.Add(new
            {
                type = "TextBlock",
                text = section.Heading,
                weight = "Bolder",
                wrap = true,
                spacing = "Medium",
                separator = isFirst,
            });
            body.Add(new { type = "TextBlock", text = items, wrap = true, spacing = "Small" });
            isFirst = false;
        }
        body.Add(new { type = "TextBlock", text = card.Footer, isSubtle = true, size = "Small", wrap = true, spacing = "Medium" });
        return TeamsMessage(body, isWide: true);
    }

    private static object TeamsFacts(MailNote note) => TeamsMessage(
    [
        new { type = "TextBlock", text = note.Subject, weight = "Bolder", size = "Medium", wrap = true },
        new { type = "FactSet", facts = FactsOf(note).Select(fact => new { title = fact.Label, value = fact.Value }).ToArray() },
        new { type = "TextBlock", text = SentBy, isSubtle = true, size = "Small" },
    ], isWide: false);

    private static object TeamsMessage(List<object> body, bool isWide)
    {
        var content = new Dictionary<string, object>
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.4",
        };
        if (isWide)
        {
            content["msteams"] = new { width = "Full" };
        }
        content["body"] = body;

        return new
        {
            type = "message",
            attachments = new[]
            {
                new { contentType = "application/vnd.microsoft.card.adaptive", content },
            },
        };
    }

    private static object Webhook(MailNote note) => new
    {
        @event = note.Tone,
        subject = note.Subject,
        facts = FactsOf(note).GroupBy(fact => fact.Label).ToDictionary(facts => facts.Key, facts => facts.First().Value),
        sentBy = Product.Lab,
        at = DateTime.UtcNow.ToString("o"),
        card = note.Card is not { } card ? null : new
        {
            state = card.Banner,
            title = card.Title,
            line = card.LineWithTime(),
            banner = Banner(card.Banner),
            sections = card.Sections.Select(section => new { heading = section.Heading, items = section.Items }).ToList(),
            footer = card.Footer,
        },
    };

    private static int ToneColor(string tone) => tone switch
    {
        "down" => 0xFF6B7D,
        "up" => 0x3DD68C,
        "warn" => 0xF2BE6B,
        _ => 0xE8542F,
    };

    private static int CardColor(string banner) => banner switch
    {
        "up" => 0x23A55A,
        "warn" => 0xF0B232,
        "test" => 0x7B7FFF,
        _ => 0xF23F43,
    };

    // from github, discord can't reach a lab's own server
    private static string Banner(string state) =>
        $"https://raw.githubusercontent.com/Rabbid85/rabbidlab/{(Product.Dev ? "dev" : "main")}/Src/RabbidLab.Server/wwwroot/Assets/alerts/{state}.png";

    // discord shows <t:...> in everyone's own time zone
    private static string DiscordLine(AlertCard card) =>
        card.LineWithTime(when => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(when, DateTimeKind.Utc)).ToUnixTimeSeconds()}:t>");

    private static List<(string Label, string Value)> FactsOf(MailNote note) => [.. note.Facts.Where(fact => fact.Value.Length > 0)];

    private static IEnumerable<AlertSection> SectionsOf(AlertCard card) => card.Sections.Where(section => section.Items.Count > 0);

    private static bool HasSections(AlertCard card) => SectionsOf(card).Any();

    private static string Sections(AlertCard card)
    {
        var texts = SectionsOf(card).Select(section => $"{section.Heading}\n{Bullets(section.Items, "• ")}");
        return string.Join("\n\n", texts);
    }

    private static string MarkedSections(AlertCard card, string bold, string bullet)
    {
        var texts = SectionsOf(card).Select(section => $"{bold}{section.Heading}{bold}\n{Bullets(section.Items.Select(Plain), bullet)}");
        return string.Join("\n\n", texts);
    }

    private static string Bullets(IEnumerable<string> items, string bullet) => string.Join("\n", items.Select(item => bullet + item));

    // slack turns <!here> into a ping
    private static string Slack(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // DB_01_OLD would come out in italics
    private static string Plain(string text) => Formatting().Replace(text, @"\$1");

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..(most - 1)] + "…";

    [GeneratedRegex(@"([\\*_~`|>])")]
    private static partial Regex Formatting();
}
