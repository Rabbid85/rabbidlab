using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>what a token has to say to be the one we asked for</summary>
public sealed record ExpectedToken(IReadOnlyCollection<string> Issuers, string Audience, string Nonce, DateTimeOffset Now);

/// <summary>an ID token, checked by hand: signature, issuer, audience, times and nonce</summary>
public static class IdToken
{
    /// <summary>worth another look at their keys</summary>
    public const string UnknownKey = "it is signed with a key that isn't listed.";

    private const string Unreadable = "it can't be read.";

    // clocks are never quite the same
    private static readonly TimeSpan Skew = TimeSpan.FromMinutes(5);

    /// <summary>no Claims unless everything is right, and Problem says what isn't</summary>
    public static (JsonElement? Claims, string? Problem) Check(string token, JsonElement keys, ExpectedToken expected)
    {
        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return (null, "it is not a signed token.");
        }

        JsonElement head;
        JsonElement claims;
        byte[] signature;
        try
        {
            head = JsonElement.Parse(Decode(parts[0]));
            claims = JsonElement.Parse(Decode(parts[1]));
            signature = Decode(parts[2]);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return (null, Unreadable);
        }

        if (head.ValueKind != JsonValueKind.Object || claims.ValueKind != JsonValueKind.Object)
        {
            return (null, Unreadable);
        }

        var signed = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        var problem = SignatureProblem(head, signed, signature, keys) ?? ClaimsProblem(claims, expected);
        return problem is null ? (claims, null) : (null, problem);
    }

    /// <summary>null when it's missing, not a text or empty</summary>
    public static string? Filled(this JsonElement element, string name) => element.Text(name) is { Length: > 0 } text ? text : null;

    private static string? SignatureProblem(JsonElement head, byte[] signed, byte[] signature, JsonElement keys)
    {
        // never "none", and never a secret both sides know
        if (head.Filled("alg") != "RS256")
        {
            return "it is not signed with RS256.";
        }

        if (head.Filled("kid") is not { } id || FindKey(keys, id) is not { } key)
        {
            return UnknownKey;
        }

        if (key.Filled("n") is not { } modulus || key.Filled("e") is not { } exponent)
        {
            return UnknownKey;
        }

        try
        {
            using var rsa = RSA.Create(new RSAParameters { Modulus = Decode(modulus), Exponent = Decode(exponent) });
            var isRight = rsa.VerifyData(signed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return isRight ? null : "its signature is wrong.";
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return "its signing key can't be used.";
        }
    }

    private static JsonElement? FindKey(JsonElement keys, string id)
    {
        foreach (var key in keys.Items("keys"))
        {
            if (key.Filled("kid") == id && key.Filled("kty") == "RSA")
            {
                return key;
            }
        }

        return null;
    }

    private static string? ClaimsProblem(JsonElement claims, ExpectedToken expected)
    {
        if (claims.Filled("iss") is not { } issuer || !expected.Issuers.Contains(issuer))
        {
            return "it was issued by someone else.";
        }

        if (!IsFor(claims, expected.Audience))
        {
            return "it was meant for another app.";
        }

        if (SecondsIn(claims, "exp") is not { } expires || expires < expected.Now - Skew)
        {
            return "it has expired.";
        }

        if (SecondsIn(claims, "nbf") > expected.Now + Skew || SecondsIn(claims, "iat") > expected.Now + Skew)
        {
            return "it is not valid yet.";
        }

        return claims.Filled("nonce") is { } nonce && SecretText.Same(nonce, expected.Nonce) ? null : "it was made for another sign-in.";
    }

    // for more than one app only when we're the one it was given to
    private static bool IsFor(JsonElement claims, string audience)
    {
        if (claims.At("aud") is not { ValueKind: JsonValueKind.Array } apps)
        {
            return claims.Text("aud") == audience;
        }

        var isListed = apps.EnumerateArray().Any(app => app.ValueKind == JsonValueKind.String && app.ValueEquals(audience));
        return isListed && (apps.GetArrayLength() == 1 || claims.Filled("azp") == audience);
    }

    // only numbers, a text that looks like one doesn't count
    private static DateTimeOffset? SecondsIn(JsonElement claims, string name)
    {
        if (claims.At(name) is not { ValueKind: JsonValueKind.Number } number)
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(number.TryGetInt64(out var seconds) ? seconds : (long) number.GetDouble());
    }

    private static byte[] Decode(string text)
    {
        var plain = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(plain + new string('=', (4 - plain.Length % 4) % 4));
    }
}
