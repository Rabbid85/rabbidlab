using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>trades a service account key for an access token of the admin it acts as</summary>
public sealed class GoogleSignIn(AppHttp http, TimeProvider clock)
{
    private const string Address = "https://oauth2.googleapis.com/token";
    private const string GrantType = "urn:ietf:params:oauth:grant-type:jwt-bearer";
    private const string Scopes = "https://www.googleapis.com/auth/admin.directory.user https://www.googleapis.com/auth/admin.directory.group";

    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Until)> tokens = new();

    /// <summary>kept until shortly before it runs out</summary>
    public async Task<string> Token(AppLink link, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var who = $"{link["admin"]}|{link.Secret!.GetHashCode()}";
        if (tokens.TryGetValue(who, out var kept) && kept.Until > now)
        {
            return kept.Token;
        }

        var token = await Ask(SignedClaims(link, now), stop);
        tokens[who] = (token, now.AddMinutes(50));
        return token;
    }

    private async Task<string> Ask(string signed, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Address)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = GrantType, ["assertion"] = signed }),
        };
        using var response = await http.Client.SendAsync(request, stop);
        var answer = AppHttp.Parse(await AppHttp.ReadText(response, stop)).GetValueOrDefault();
        var token = answer.Value("access_token");
        if (response.IsSuccessStatusCode && token.Length > 0)
        {
            return token;
        }

        var reason = AppJson.FirstOf(answer.Value("error_description"), answer.Value("error"), response.ReasonPhrase ?? "");
        throw new AppProblem($"Google refused the sign-in: {reason}. Check domain-wide delegation for the service account, and its scopes.");
    }

    // a JWT, signed with the private key in the key file
    private static string SignedClaims(AppLink link, DateTimeOffset now)
    {
        var key = AppHttp.Parse(link.Secret!)!.Value;
        var claims = new Dictionary<string, object>
        {
            ["iss"] = key.Value("client_email"),
            ["sub"] = link["admin"],
            ["scope"] = Scopes,
            ["aud"] = Address,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(55).ToUnixTimeSeconds(),
        };
        var text = $"{Encoded("""{"alg":"RS256","typ":"JWT"}"""u8)}.{Encoded(JsonSerializer.SerializeToUtf8Bytes(claims))}";

        using var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(key.Value("private_key"));
        }
        catch (Exception problem) when (problem is ArgumentException or CryptographicException)
        {
            throw new AppProblem("The private key in the service account key could not be read.");
        }

        var signature = rsa.SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{text}.{Encoded(signature)}";
    }

    private static string Encoded(ReadOnlySpan<byte> bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);
}
