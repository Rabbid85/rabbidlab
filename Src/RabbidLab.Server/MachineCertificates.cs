using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

/// <summary>this computer's own certificate stores</summary>
[SupportedOSPlatform("windows")]
public static class MachineCertificates
{
    public static void Trust(X509Certificate2 cert)
    {
        using var roots = Open(StoreName.Root, OpenFlags.ReadWrite);
        roots.Add(X509CertificateLoader.LoadCertificate(cert.RawData));
    }

    public static void Distrust(string thumbprint)
    {
        using var roots = Open(StoreName.Root, OpenFlags.ReadWrite);
        foreach (var trusted in roots.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false))
        {
            roots.Remove(trusted);
        }
    }

    /// <summary>old versions kept one certificate in the store with a key of its own</summary>
    public static bool HasOldOnes(string friendlyName)
    {
        using var personal = Open(StoreName.My, OpenFlags.ReadOnly);
        return personal.Certificates.Any(c => c.FriendlyName == friendlyName);
    }

    public static void RemoveOldOnes(string friendlyName, X509Certificate2 console, Action<string> distrust)
    {
        using var personal = Open(StoreName.My, OpenFlags.ReadWrite);
        foreach (var old in personal.Certificates.Where(c => c.FriendlyName == friendlyName).ToList())
        {
            distrust(old.Thumbprint);

            // never the key the console itself uses
            if (!NameCerts.SameKey(old, console))
            {
                DeletePrivateKey(old);
            }

            personal.Remove(old);
        }
    }

    private static X509Store Open(StoreName name, OpenFlags flags)
    {
        var store = new X509Store(name, StoreLocation.LocalMachine);
        store.Open(flags);
        return store;
    }

    private static void DeletePrivateKey(X509Certificate2 cert)
    {
        try
        {
            using var key = cert.GetRSAPrivateKey();
            if (key is RSACng cng)
            {
                cng.Key.Delete();
            }
        }
        catch (CryptographicException)
        {
            // already gone or not readable, without its certificate it's no use to anybody
        }
    }
}
