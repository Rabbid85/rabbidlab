using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what clients get from this server: the MSI, the GPO template, and the certificate they should trust</summary>
public static partial class ClientFiles
{
    /// <summary>what people see when the MSI isn't there</summary>
    public const string NoInstaller = "The client installer is not on this server. Download it from the Rabbid Lab release on GitHub.";

    private static readonly Lock Gate = new();
    private static X509Certificate2? certificate;
    private static bool isRead;

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Client");

    public static string Msi => Path.Combine(Folder, "RabbidLab-Client.msi");

    public static string Policy => Path.Combine(Folder, "RabbidLab-Client-Policy.zip");

    /// <summary>over HTTPS our address and key are in the name, the client reads them back and connects by itself</summary>
    public static string DownloadName(string version, string scheme, HostString host, string? key)
    {
        if (scheme != "https" || !host.HasValue || !HostInFileName().IsMatch(host.Host))
        {
            return $"RabbidLab-Client-{version}.msi";
        }

        var address = $"{host.Host.ToLowerInvariant()}@{host.Port ?? 443}";
        return key is null ? $"RabbidLab-Client-{version}@{address}.msi" : $"RabbidLab-Client-{version}@{address}@{key}.msi";
    }

    /// <summary>null over HTTP</summary>
    public static string? Fingerprint(IConfiguration config) => Certificate(config) is { } cert ? Fingerprint(cert) : null;

    public static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData));

    /// <summary>this is what clients trust. Certificates for added addresses have the same key, so it's good at every address</summary>
    public static string? KeyFingerprint(IConfiguration config) => Certificate(config) is { } cert ? NameCerts.KeyFingerprint(cert) : null;

    /// <summary>the one console.json picks from the store, null over HTTP</summary>
    public static X509Certificate2? Certificate(IConfiguration config)
    {
        lock (Gate)
        {
            // once is enough, Kestrel keeps serving the one it started with too
            if (!isRead)
            {
                certificate = Read(config);
                isRead = true;
            }

            return certificate;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9.-]{1,253}$")]
    private static partial Regex HostInFileName();

    private static X509Certificate2? Read(IConfiguration config)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return config.GetSection("Kestrel:Endpoints").GetChildren()
            .Select(endpoint => Find(endpoint.GetSection("Certificate")))
            .FirstOrDefault(found => found is not null);
    }

    private static X509Certificate2? Find(IConfigurationSection chosen)
    {
        if (chosen["Subject"] is not { Length: > 0 } subject)
        {
            return null;
        }

        var location = Enum.TryParse<StoreLocation>(chosen["Location"], true, out var parsed) ? parsed : StoreLocation.CurrentUser;
        try
        {
            using var store = new X509Store(chosen["Store"] ?? "My", location);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Find(X509FindType.FindBySubjectName, subject, false)
                .Where(cert => cert.HasPrivateKey && cert.NotAfter > DateTime.Now)
                .MaxBy(cert => cert.NotAfter);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
