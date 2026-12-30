using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>who the company says somebody is</summary>
public sealed record CompanyClaims
{
    /// <summary>it asked for a second step</summary>
    public const string Done = "done";

    /// <summary>it said how they signed in, and there was no second step</summary>
    public const string Skipped = "skipped";

    /// <summary>it didn't say</summary>
    public const string Unsaid = "unsaid";

    /// <summary>what we call them, an address of some kind</summary>
    public string? Email { get; init; }

    /// <summary>only the email itself, Google accounts are matched by it the first time</summary>
    public string? Mail { get; init; }

    /// <summary>the AD account's SID, when Microsoft synced it from there</summary>
    public string? Sid { get; init; }

    /// <summary>Google's own id for the account, that one never changes</summary>
    public string? Subject { get; init; }

    public string Step { get; init; } = Unsaid;

    public static CompanyClaims From(JsonElement claims) => new()
    {
        Email = claims.Filled("email") ?? claims.Filled("preferred_username") ?? claims.Filled("upn"),
        Mail = claims.Filled("email"),
        Sid = claims.Filled("onprem_sid"),
        Subject = claims.Filled("sub"),
        Step = StepIn(claims),
    };

    private static string StepIn(JsonElement claims)
    {
        if (claims.At("amr") is not { ValueKind: JsonValueKind.Array } methods)
        {
            return Unsaid;
        }

        var isDone = methods.EnumerateArray().Any(method => method.ValueKind == JsonValueKind.String && method.ValueEquals("mfa"));
        return isDone ? Done : Skipped;
    }
}
