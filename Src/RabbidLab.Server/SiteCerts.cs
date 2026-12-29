using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

/// <summary>Days is below 0 once it has expired, Self is self-signed</summary>
public sealed record LinkCert(int Days, bool Self, string? By = null);

/// <summary>certificates the checks came across anyway, by host</summary>
public static class SiteCerts
{
    private const int Most = 2048;

    private static readonly ConcurrentDictionary<string, SeenCert> Seen = new(StringComparer.OrdinalIgnoreCase);

    private sealed record SeenCert(DateTime Ends, bool IsSelfSigned, string Issuer);

    /// <summary>for SslOptions. Takes any certificate, half of what we check signs its own</summary>
    public static bool Note(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if (sender is SslStream { TargetHostName.Length: > 0 } connection && certificate is X509Certificate2 seen)
        {
            Keep(connection.TargetHostName, seen);
        }
        return true;
    }

    public static void Keep(string host, int port, X509Certificate2 certificate) => Keep($"{host}:{port}", certificate);

    private static void Keep(string key, X509Certificate2 certificate)
    {
        if (Seen.Count >= Most && !Seen.ContainsKey(key))
        {
            return;
        }

        Seen[key] = new SeenCert(
            certificate.NotAfter.ToUniversalTime(),
            certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData),
            certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: true));
    }

    /// <summary>null for http, or when it wasn't checked yet</summary>
    public static LinkCert? Of(string url, DateTime now)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }
        return Find(address.Host, now);
    }

    public static LinkCert? Of(string host, int port, DateTime now) => Find($"{host}:{port}", now);

    private static LinkCert? Find(string key, DateTime now)
    {
        if (!Seen.TryGetValue(key, out var certificate))
        {
            return null;
        }
        var days = (int) Math.Floor((certificate.Ends - now).TotalDays);
        return new LinkCert(days, certificate.IsSelfSigned, certificate.Issuer);
    }
}
