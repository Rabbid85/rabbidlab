using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what an alert looks like in each app</summary>
public static partial class ChannelCards
{
    // a computer named @everyone shouldn't ping the whole channel
    private static readonly object NoPings = new { parse = Array.Empty<string>() };

    private static string SentBy => $"Sent by {Product.Lab}";

    /// <summary>discord's new layout, the numbers are their component types. link is where the button goes, null leaves it out</summary>
    public static object Discord(AlertCard card, string? link)
    {
        var words = new { type = 10, content = Cut($"## {Plain(card.Title)}\n{DiscordWords(card)}", 3800) };
        var icon = new { type = 11, media = new { url = IconOf(card) }, description = card.Title };
        var parts = new List<object>
        {
            new { type = 9, components = new[] { words }, accessory = icon },
        };
        if (link is not null)
        {
            var button = new { type = 2, style = 5, label = $"Open in {Product.Title}", url = link };
            parts.Add(new { type = 1, components = new[] { button } });
        }

        return new
        {
            username = Product.Lab,
            allowed_mentions = NoPings,
            flags = 32768,
            components = new object[]
            {
                new { type = 17, components = parts },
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
            attach = card is null ? null : PictureOf(card),
            filename = card is null ? null : $"{card.PictureName}.png",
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
                description = Cut($"{card.LineWithTime(DiscordTime)}\n\n{MarkedSections(card, "**", "- ")}".Trim(), 4000),
                color = CardColor(card),
                image = new { url = PictureOf(card) },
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
            new { type = "image", image_url = PictureOf(card), alt_text = card.Title },
            new { type = "header", text = new { type = "plain_text", text = Cut(card.Title, 150) } },
            new { type = "section", text = SlackText(SlackLine.Escape(card.LineWithTime()), 2900) },
        };
        if (HasSections(card))
        {
            blocks.Add(new { type = "divider" });
            blocks.Add(new { type = "section", text = SlackText(SlackLine.Escape(MarkedSections(card, "*", "• ")), 2900) });
        }
        blocks.Add(new { type = "context", elements = new[] { SlackText(SlackLine.Escape(card.Footer), 300) } });
        return new { text = card.Title, blocks };
    }

    private static object SlackFacts(MailNote note)
    {
        var fields = FactsOf(note).Take(10).Select(fact => SlackText($"*{SlackLine.Escape(fact.Label)}*\n{SlackLine.Escape(fact.Value)}", 2000));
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
            new { type = "Image", url = PictureOf(card), size = "Stretch", altText = card.Title },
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
            banner = PictureOf(card),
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

    private static int CardColor(AlertCard card) => card.PictureName switch
    {
        "up" or "online" => 0x23A55A,
        "warn" or "warning" => 0xF0B232,
        "test" => 0x7B7FFF,
        "info" => 0x9AA1B5,
        _ => 0xF23F43,
    };

    // from github, discord can't reach a lab's own server
    private static string PictureFolder
    {
        get
        {
            var branch = Product.Dev ? "dev" : "main";
            return $"https://raw.githubusercontent.com/Rabbid85/rabbidlab/{branch}/Src/RabbidLab.Server/wwwroot/Assets/alerts";
        }
    }

    private static string PictureOf(AlertCard card) => $"{PictureFolder}/{card.PictureName}.png";

    // the same picture as a square, for beside the words
    private static string IconOf(AlertCard card) => $"{PictureFolder}/icons/{card.PictureName}.png";

    // discord shows <t:...> in everyone's own time zone
    private static string DiscordTime(DateTime when) =>
        $"<t:{new DateTimeOffset(DateTime.SpecifyKind(when, DateTimeKind.Utc)).ToUnixTimeSeconds()}:t>";

    // the line, then the sections in small print
    private static string DiscordWords(AlertCard card)
    {
        var small = SmallPrint(card).Select(line => $"-# {line}");
        return string.Join("\n", [card.SummaryWithTime(DiscordTime), .. small]);
    }

    // one line for what reads without a heading, then a line for each section that doesn't
    private static List<string> SmallPrint(AlertCard card)
    {
        var facts = new List<string>();
        var lists = new List<string>();
        foreach (var section in SectionsOf(card))
        {
            var items = section.Items.Where(item => !card.InSummary.Contains(item)).Select(Plain).ToList();
            if (section.NeedsHeading && items.Count > 0)
            {
                lists.Add($"{Words(section.Heading)}: {string.Join(" · ", items)}");
            }
            else
            {
                facts.AddRange(items);
            }
        }

        List<string> lines = facts.Count > 0 ? [string.Join(" · ", facts), .. lists] : lists;

        // the lab's name is already who posted it
        if (card.Footer != Product.Lab)
        {
            lines.Add(Plain(card.Footer));
        }
        return lines;
    }

    // "🔻 Also down" without its picture
    private static string Words(string heading) => heading[(heading.IndexOf(' ') + 1)..];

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

    // DB_01_OLD would come out in italics
    private static string Plain(string text) => Formatting().Replace(text, @"\$1");

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..(most - 1)] + "…";

    [GeneratedRegex(@"([\\*_~`|>])")]
    private static partial Regex Formatting();
}
