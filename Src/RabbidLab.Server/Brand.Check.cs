using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

public static partial class Brand
{
    private static readonly string[] IconKinds = ["data:image/png;base64,", "data:image/svg+xml;base64,"];

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Tag();

    /// <summary>why it can't be saved, null when it can</summary>
    public static string? Problem(BrandForm form) =>
        NameProblem(form.Name, "The name")
        ?? NameProblem(form.ClientName, "The name on people's computers")
        ?? IconProblem(form.Icon)
        ?? AccentProblem(form.Accent)
        ?? TaglineProblem(form.Tagline)
        ?? ChoiceProblem(form.Background, Backgrounds, "Select a sign-in background from the list.")
        ?? ChoiceProblem(form.Card, Cards, "Select a sign-in card from the list.")
        ?? ChoiceProblem(form.Size, Sizes, "Select a sign-in card size from the list.")
        ?? ChoiceProblem(form.Quote, QuoteModes, "Select when the quote changes from the list.")
        ?? ChoiceProblem(form.QuoteKind, QuoteKinds, "Select a kind of quote from the list.")
        ?? QuotesProblem(form.Quotes ?? [])
        ?? LookProblem(form.Look);

    private static bool IsOneLine(string text, int longest) => text.Trim().Length <= longest && !text.Any(char.IsControl);

    private static string? NameProblem(string? name, string what) =>
        string.IsNullOrEmpty(name) || IsOneLine(name, NameLength) ? null : $"{what} can be up to {NameLength} characters on one line.";

    private static string? IconProblem(string? icon)
    {
        if (string.IsNullOrEmpty(icon))
        {
            return null;
        }

        if (Array.Find(IconKinds, k => icon.StartsWith(k, StringComparison.Ordinal)) is not { } kind)
        {
            return "The icon must be a PNG or SVG file.";
        }

        var encoded = icon[kind.Length..];
        var isTooLong = encoded.Length > IconBytes * 4 / 3 + 4;
        if (isTooLong || !Convert.TryFromBase64String(encoded, new byte[encoded.Length], out var bytes))
        {
            return $"The icon is not a PNG or SVG file {Product.Title} can read, or it is larger than 256 KB.";
        }

        return bytes > IconBytes ? "The icon must be smaller than 256 KB." : null;
    }

    private static string? AccentProblem(string? accent) =>
        string.IsNullOrEmpty(accent) || HexColor().IsMatch(accent) ? null : "The accent colour must be a hex colour, such as #3D7FE6.";

    private static string? TaglineProblem(string? tagline)
    {
        if (string.IsNullOrEmpty(tagline))
        {
            return null;
        }

        if (!IsOneLine(tagline, TaglineLength))
        {
            return $"The tagline can be up to {TaglineLength} characters on one line.";
        }

        var unknown = Tag().Matches(tagline).Select(m => m.Groups[1].Value).FirstOrDefault(t => !Tags.Contains(t));
        return unknown is null ? null : $"{{{unknown}}} is not a valid tag. Use {string.Join(", ", Tags.Select(t => $"{{{t}}}"))}.";
    }

    private static string? ChoiceProblem(string? choice, string[] choices, string problem) =>
        string.IsNullOrEmpty(choice) || choices.Contains(choice) ? null : problem;

    private static string? QuotesProblem(IReadOnlyList<SignInQuote> quotes)
    {
        if (quotes.Count > QuoteCount)
        {
            return $"The lab can have up to {QuoteCount} quotes of its own.";
        }

        foreach (var quote in quotes)
        {
            if (string.IsNullOrWhiteSpace(quote?.Text) || !IsOneLine(quote.Text, QuoteLength))
            {
                return $"Each quote must be on one line and up to {QuoteLength} characters.";
            }

            if (quote.By is not null && !IsOneLine(quote.By, QuoteByLength))
            {
                return $"The name under a quote can be up to {QuoteByLength} characters.";
            }
        }

        return null;
    }

    private static string? LookProblem(JsonElement? look)
    {
        var isFine = look is not { } sent || (sent.ValueKind == JsonValueKind.Object && sent.GetRawText().Length <= LookLength);
        return isFine ? null : "The lab's look could not be saved. Reload the page and try again.";
    }
}
