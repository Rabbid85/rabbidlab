using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

/// <summary>What the server hands to clients: the client MSI and the GPO template from the Client folder (build.ps1 puts them there), and its HTTPS certificate fingerprint.</summary>
public static class ClientFiles
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Client");

    public static string Msi => Path.Combine(Folder, "RabbidLab-Client.msi");

    public static string Policy => Path.Combine(Folder, "RabbidLab-Client-Policy.zip");

    /// <summary>what people see when the MSI isn't there</summary>
    public const string NoInstaller = "The client installer is not on this server. Download it from the Rabbid Lab release on GitHub.";

    /// <summary>The MSI's download name. Over HTTPS it embeds this server's address, port and key fingerprint, which the installed client reads back (Settings.FromName) to connect by itself. Plain name if the address can't go in a file name.</summary>
    public static string DownloadName(string version, string scheme, HostString host, string? key) =>
        scheme == "https" && host.HasValue && System.Text.RegularExpressions.Regex.IsMatch(host.Host, "^[A-Za-z0-9.-]{1,253}$")
            ? $"RabbidLab-Client-{version}@{host.Host.ToLowerInvariant()}@{host.Port ?? 443}{(key is null ? "" : $"@{key}")}.msi"
            : $"RabbidLab-Client-{version}.msi";

    /// <summary>SHA-256 fingerprint of the HTTPS certificate. Null over HTTP or if not found.</summary>
    public static string? Fingerprint(IConfiguration config) => Certificate(config) is { } cert ? Fingerprint(cert) : null;

    public static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData));

    /// <summary>SHA-256 fingerprint of that certificate's public key. This is what clients get: certs for added console addresses share the key (ConsoleCertificates.cs), so it is valid at every address.</summary>
    public static string? KeyFingerprint(IConfiguration config) => Certificate(config) is { } cert ? NameCerts.KeyFingerprint(cert) : null;

    /// <summary>The HTTPS certificate console.json selects (a subject in a cert store). Null over HTTP or if not found.</summary>
    public static X509Certificate2? Certificate(IConfiguration config)
    {
        lock (Gate)
        {
            // Read once: Rabbid Lab serves the certificate it started with until it restarts.
            if (!read)
            {
                certificate = Read(config);
                read = true;
            }
            return certificate;
        }
    }

    private static readonly Lock Gate = new();
    private static X509Certificate2? certificate;
    private static bool read;

    private static X509Certificate2? Read(IConfiguration config)
    {
        foreach (var endpoint in config.GetSection("Kestrel:Endpoints").GetChildren())
        {
            var c = endpoint.GetSection("Certificate");
            if (string.IsNullOrEmpty(c["Subject"]) || !OperatingSystem.IsWindows())
            {
                continue;
            }
            try
            {
                using var store = new X509Store(c["Store"] ?? "My", Enum.TryParse<StoreLocation>(c["Location"], true, out var where) ? where : StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadOnly);
                var found = store.Certificates.Find(X509FindType.FindBySubjectName, c["Subject"]!, false).Cast<X509Certificate2>()
                    .Where(x => x.HasPrivateKey && x.NotAfter > DateTime.Now).OrderByDescending(x => x.NotAfter).FirstOrDefault();
                if (found is not null)
                {
                    return found;
                }
            }
            catch (CryptographicException)
            {
                // Not one to read: the next endpoint, or none.
            }
        }
        return null;
    }
}
