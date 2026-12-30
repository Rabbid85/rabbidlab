using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>the lab's name, icon, colours and sign-in card, the same for everybody</summary>
public static partial class Brand
{
    public const int NameLength = 40;
    public const int TaglineLength = 60;
    public const int IconBytes = 256 * 1024;
    public const int QuoteCount = 50;
    public const int QuoteLength = 200;
    public const int QuoteByLength = 60;
    public const int LookLength = 4096;

    /// <summary>{username} and so on in a tagline, brand.js fills them in</summary>
    public static readonly string[] Tags = ["name", "username", "hostname", "domain", "version", "role"];

    /// <summary>drawn by backdrop.js</summary>
    public static readonly string[] Backgrounds = ["none", "squares", "bubbles", "glass", "net", "fireflies", "fizz", "lava", "stars", "embers"];

    public static readonly string[] Cards = ["whole", "open"];
    public static readonly string[] Sizes = ["now", "larger", "largest"];
    public static readonly string[] QuoteModes = ["visit", "day", "off"];
    public static readonly string[] QuoteKinds = ["motivational", "funny", "wisdom", "mix", "own"];

    /// <summary>the lab's name for messages, see Product.Lab. Null when it has none</summary>
    public static string? Named { get; internal set; }

    public static object Read(ConsoleSettings settings) => new
    {
        name = settings.LabName,
        icon = settings.LabIcon,
        accent = settings.Accent,
        tagline = settings.LabTagline,
        clientName = settings.ClientName,
        background = OneOf(Backgrounds, settings.SignInBackground, "squares"),
        card = OneOf(Cards, settings.SignInCard, "whole"),
        size = OneOf(Sizes, settings.SignInSize, "larger"),
        quote = OneOf(QuoteModes, settings.SignInQuote, "visit"),
        quoteKind = OneOf(QuoteKinds, settings.SignInQuoteKind, "motivational"),
        quotes = settings.SignInQuotes ?? [],
        look = ReadLook(settings.LabLook),
    };

    /// <summary>only after Problem said nothing</summary>
    public static void Apply(ConsoleSettings settings, BrandForm form)
    {
        if (form.Name is not null)
        {
            settings.LabName = PlainText.Trimmed(form.Name);
        }

        if (form.ClientName is not null)
        {
            settings.ClientName = PlainText.Trimmed(form.ClientName);
        }

        if (form.Icon is not null)
        {
            settings.LabIcon = NullIfEmpty(form.Icon);
        }

        if (form.Accent is not null)
        {
            settings.Accent = NullIfEmpty(form.Accent.ToUpperInvariant());
        }

        if (form.Tagline is not null)
        {
            settings.LabTagline = PlainText.Trimmed(form.Tagline);
        }

        ApplySignIn(settings, form);

        // an empty object puts Rabbid Lab's own look back
        if (form.Look is { } look)
        {
            settings.LabLook = look.EnumerateObject().Any() ? look.GetRawText() : null;
        }
    }

    private static void ApplySignIn(ConsoleSettings settings, BrandForm form)
    {
        if (form.Background is not null)
        {
            settings.SignInBackground = NullIfEmpty(form.Background);
        }

        if (form.Card is not null)
        {
            settings.SignInCard = NullIfEmpty(form.Card);
        }

        if (form.Size is not null)
        {
            settings.SignInSize = NullIfEmpty(form.Size);
        }

        if (form.Quote is not null)
        {
            settings.SignInQuote = NullIfEmpty(form.Quote);
        }

        if (form.QuoteKind is not null)
        {
            settings.SignInQuoteKind = NullIfEmpty(form.QuoteKind);
        }

        if (form.Quotes is { } quotes)
        {
            List<SignInQuote> cleaned = [.. quotes.Select(q => new SignInQuote(q.Text.Trim(), PlainText.Trimmed(q.By)))];
            settings.SignInQuotes = cleaned.Count > 0 ? cleaned : null;
        }
    }

    private static string? NullIfEmpty(string text) => text.Length > 0 ? text : null;

    // a saved one that left the list since falls back too
    private static string OneOf(string[] choices, string? saved, string usual) =>
        saved is not null && choices.Contains(saved) ? saved : usual;

    private static JsonElement? ReadLook(string? saved)
    {
        if (saved is null)
        {
            return null;
        }

        try
        {
            var look = JsonElement.Parse(saved);
            return look.ValueKind == JsonValueKind.Object ? look : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
