using System.Buffers.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>the certificate the app signs in with, only Public ever goes to Microsoft</summary>
public sealed record CloudCertificate(byte[] Pfx, byte[] Public, string Thumbprint)
{
    /// <summary>good for two years</summary>
    public static CloudCertificate New(string name)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        return new CloudCertificate(made.Export(X509ContentType.Pfx), made.RawData, made.Thumbprint);
    }

    /// <summary>the signed note the app signs in with, good for ten minutes</summary>
    public static string Sign(X509Certificate2 certificate, string appId, string audience, DateTimeOffset at)
    {
        var now = at.ToUnixTimeSeconds();
        var head = Encode(new()
        {
            ["alg"] = "RS256",
            ["typ"] = "JWT",
            ["x5t"] = Base64Url.EncodeToString(certificate.GetCertHash()),
        });
        var body = Encode(new()
        {
            ["aud"] = audience,
            ["iss"] = appId,
            ["sub"] = appId,
            ["jti"] = Guid.NewGuid().ToString(),
            ["nbf"] = now - 60,
            ["exp"] = now + 600,
        });
        using var key = certificate.GetRSAPrivateKey() ?? throw new CloudProblem("The app's certificate has no private key.");
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{head}.{body}.{Base64Url.EncodeToString(signature)}";
    }

    /// <summary>the permissions a token says the app has, null when it can't be read</summary>
    public static List<string>? PermissionsIn(string token)
    {
        if (token.Split('.') is not [_, var body, _])
        {
            return null;
        }

        try
        {
            var claims = JsonElement.Parse(Base64Url.DecodeFromChars(body));
            return claims.At("roles") is null ? null : claims.Texts("roles");
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    private static string Encode(Dictionary<string, object> part) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(part));
}
