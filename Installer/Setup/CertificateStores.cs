using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Setup;

/// <summary>this computer's Personal and Trusted Root certificates</summary>
internal sealed class CertificateStores : IDisposable
{
    // the console names its own certificate and its authority's key like this
    private const string ConsoleAddresses = Edition.Name + " console addresses";

    private readonly X509Store personal = new X509Store(StoreName.My, StoreLocation.LocalMachine);
    private readonly X509Store trusted = new X509Store(StoreName.Root, StoreLocation.LocalMachine);

    public CertificateStores()
    {
        personal.Open(OpenFlags.ReadWrite);
        trusted.Open(OpenFlags.ReadWrite);
    }

    public IEnumerable<X509Certificate2> Personal => personal.Certificates.Cast<X509Certificate2>();

    public static List<X509Certificate2> ReadPersonal()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadOnly);
        return store.Certificates.Cast<X509Certificate2>().ToList();
    }

    public void Add(X509Certificate2 certificate)
    {
        personal.Add(certificate);
        trusted.Add(new X509Certificate2(certificate.RawData));
    }

    /// <summary>their private keys go too, but never the key of the one in use</summary>
    public void Remove(IEnumerable<X509Certificate2> certificates, X509Certificate2 inUse)
    {
        var keptKey = inUse?.GetPublicKeyString();
        foreach (var certificate in certificates.ToList())
        {
            if (certificate.GetPublicKeyString() != keptKey)
            {
                DeletePrivateKey(certificate);
            }

            personal.Remove(certificate);
            RemoveTrust(certificate.Thumbprint);
        }
    }

    /// <summary>everything Setup and the console made on this computer</summary>
    public static void RemoveOwn()
    {
        using (var stores = new CertificateStores())
        {
            var own = stores.Personal.Where(certificate => ConsoleCertificate.IsMadeBySetup(certificate)
                || certificate.FriendlyName == ConsoleAddresses);
            stores.Remove(own, inUse: null);
            stores.RemoveConsoleTrust();
        }

        DeleteAuthorityKey();
    }

    public void Dispose()
    {
        personal.Dispose();
        trusted.Dispose();
    }

    // the console keeps its authority and its own certificate as files, this computer trusts both
    private void RemoveConsoleTrust()
    {
        foreach (var name in new[] { "console-ca.cer", "console-names-local.cer" })
        {
            try
            {
                var path = Path.Combine(Edition.DataDir, name);
                if (File.Exists(path))
                {
                    using var certificate = new X509Certificate2(File.ReadAllBytes(path));
                    RemoveTrust(certificate.Thumbprint);
                }
            }
            catch (Exception e) when (e is CryptographicException || e is IOException || e is UnauthorizedAccessException)
            {
                // damaged file, no way to tell which one it was
            }
        }
    }

    private void RemoveTrust(string thumbprint)
    {
        foreach (var certificate in trusted.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, false))
        {
            trusted.Remove(certificate);
        }
    }

    private static void DeleteAuthorityKey()
    {
        var provider = CngProvider.MicrosoftSoftwareKeyStorageProvider;
        try
        {
            if (CngKey.Exists(ConsoleAddresses, provider, CngKeyOpenOptions.MachineKey))
            {
                using var key = CngKey.Open(ConsoleAddresses, provider, CngKeyOpenOptions.MachineKey);
                key.Delete();
            }
        }
        catch (CryptographicException)
        {
            // already gone
        }
    }

    // removing a certificate leaves the file with its key behind
    private static void DeletePrivateKey(X509Certificate2 certificate)
    {
        try
        {
            using var key = certificate.GetRSAPrivateKey();
            if (key is RSACng cng)
            {
                cng.Key.Delete();
            }
            else if (key is RSACryptoServiceProvider provider)
            {
                provider.PersistKeyInCsp = false;
                provider.Clear();
            }
        }
        catch (CryptographicException)
        {
            // gone or unreadable, without its certificate nothing uses it
        }
    }
}
