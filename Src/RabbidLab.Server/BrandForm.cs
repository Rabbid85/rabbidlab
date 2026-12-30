using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>null leaves a part as it is, an empty string puts Rabbid Lab's own back</summary>
public sealed record BrandForm(
    string? Name,
    string? Icon,
    string? Accent,
    string? Tagline = null,
    string? Background = null,
    string? Card = null,
    string? Size = null,
    string? Quote = null,
    string? QuoteKind = null,
    IReadOnlyList<SignInQuote>? Quotes = null,
    JsonElement? Look = null,
    string? ClientName = null);

/// <summary>a quote for the sign-in card and who said it</summary>
public sealed record SignInQuote(string Text, string? By);
