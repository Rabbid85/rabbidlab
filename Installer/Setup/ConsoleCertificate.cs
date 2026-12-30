using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Setup;

/// <summary>the HTTPS certificate: one Setup makes and this computer trusts, or one that's already here</summary>
internal static class ConsoleCertificate
{
    private const string FriendlyName = Edition.Name + " console";
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
    private const string SubjectAlternativeName = "2.5.29.17";

    private sealed class Names
    {
        public List<string> Dns = new List<string>();
        public List<string> Addresses;

        public IEnumerable<string> All => Dns.Concat(Addresses);

        public override string ToString() => string.Join(", ", All);
    }

    public static void Prepare(Choices choices, SetupLog log)
    {
        if (choices.CertificateSubject.Length > 0)
        {
            var found = Find(choices.CertificateSubject)
                ?? throw new InvalidOperationException($"Setup could not find a valid certificate with a private key whose subject contains \"{choices.CertificateSubject}\" in the Local Computer > Personal certificate store. Import the certificate with its private key, or select a different certificate.");
            log.Write($"Using the certificate {found.Subject} ({found.Thumbprint}).");
            return;
        }

        var names = NamesFor(choices);
        using var stores = new CertificateStores();
        var made = stores.Personal.Where(IsMadeBySetup).ToList();
        var keep = made.FirstOrDefault(certificate => IsGoodForAMonth(certificate) && Covers(certificate, names));
        if (keep != null)
        {
            log.Write($"Keeping the existing certificate created by Setup ({keep.Thumbprint}).");
            return;
        }

        if (made.Any(certificate => certificate.HasPrivateKey) && Renew(stores, made, names, log))
        {
            return;
        }

        stores.Remove(made, inUse: null);
        Create(stores, names, log);
    }

    public static bool IsMadeBySetup(X509Certificate2 certificate) =>
        certificate.Subject == Edition.CertSubject && certificate.FriendlyName == FriendlyName;

    /// <summary>a valid one with a private key whose subject has the text in it, or null</summary>
    public static X509Certificate2 Find(string subject)
    {
        return CertificateStores.ReadPersonal()
            .Where(certificate => certificate.HasPrivateKey && certificate.NotAfter > DateTime.Now)
            .Where(certificate => certificate.Subject.IndexOf(subject, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(certificate => certificate.NotAfter)
            .FirstOrDefault();
    }

    /// <summary>the ones on this computer the console could use, without Setup's own</summary>
    public static List<X509Certificate2> Usable()
    {
        return CertificateStores.ReadPersonal()
            .Where(certificate => certificate.HasPrivateKey && certificate.NotBefore <= DateTime.Now && certificate.NotAfter > DateTime.Now)
            .Where(certificate => !string.Equals(certificate.Subject, Edition.CertSubject, StringComparison.OrdinalIgnoreCase))
            .Where(IsForServers)
            .OrderBy(certificate => certificate.GetNameInfo(X509NameType.SimpleName, false), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // no list of uses at all means good for everything
    private static bool IsForServers(X509Certificate2 certificate) =>
        certificate.Extensions
            .OfType<X509EnhancedKeyUsageExtension>()
            .All(extension => extension.EnhancedKeyUsages.Cast<Oid>().Any(use => use.Value == ServerAuthentication));

    private static Names NamesFor(Choices choices)
    {
        var names = new Names { Addresses = ThisComputer.Addresses() };
        if (choices.ExtraName.Length > 0)
        {
            names.Dns.Add(choices.ExtraName.ToLowerInvariant());
            names.Dns.Add(choices.ExtraFullName.ToLowerInvariant());
        }

        names.Dns.Add(ThisComputer.FullName);
        names.Dns.Add(ThisComputer.ShortName);
        names.Dns.Add("localhost");
        names.Dns = names.Dns.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names;
    }

    private static bool IsGoodForAMonth(X509Certificate2 certificate) => certificate.NotAfter > DateTime.Now.AddDays(30);

    private static bool Covers(X509Certificate2 certificate, Names names)
    {
        var extension = certificate.Extensions.Cast<X509Extension>().FirstOrDefault(e => e.Oid.Value == SubjectAlternativeName);
        if (extension == null)
        {
            return false;
        }

        // DNS Name=rabbidlab, IP Address=192.0.2.19
        var covered = extension.Format(false)
            .Split(',', '\r', '\n')
            .Select(entry => entry.Substring(entry.IndexOf('=') + 1).Trim());
        return !names.All.Except(covered, StringComparer.OrdinalIgnoreCase).Any();
    }

    // clients pin the key, a new one would cut every client off
    private static bool Renew(CertificateStores stores, List<X509Certificate2> made, Names names, SetupLog log)
    {
        var previous = made.Where(certificate => certificate.HasPrivateKey).OrderByDescending(certificate => certificate.NotAfter).First();
        try
        {
            // never disposed, the new certificate uses it too
            var key = previous.GetRSAPrivateKey();
            using var renewed = SelfSign(key, names);
            renewed.FriendlyName = FriendlyName;
            stores.Add(renewed);
            stores.Remove(made, inUse: renewed);
            log.Write($"Made the certificate again for {names} with the same key ({renewed.Thumbprint}), so computers running the client stay connected.");
            return true;
        }
        catch (Exception e) when (e is CryptographicException || e is InvalidOperationException || e is NotSupportedException)
        {
            // one that misses a new address beats one no client trusts
            if (!IsGoodForAMonth(previous))
            {
                return false;
            }

            log.Write($"Keeping the existing certificate ({previous.Thumbprint}). It could not be made again with the same key: {e.Message}");
            return true;
        }
    }

    private static void Create(CertificateStores stores, Names names, SetupLog log)
    {
        using var key = RSA.Create(2048);
        using var created = SelfSign(key, names);

        // only administrators and SYSTEM can read a key stored for the computer
        var keyStorage = X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet;
        var stored = new X509Certificate2(created.Export(X509ContentType.Pfx, ""), "", keyStorage) { FriendlyName = FriendlyName };
        stores.Add(stored);
        log.Write($"Created a certificate for {names} ({stored.Thumbprint}) and trusted it on this computer.");
    }

    private static X509Certificate2 SelfSign(RSA key, Names names)
    {
        var alternativeNames = new SubjectAlternativeNameBuilder();
        names.Dns.ForEach(alternativeNames.AddDnsName);
        names.Addresses.ForEach(address => alternativeNames.AddIpAddress(IPAddress.Parse(address)));

        var usages = X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment;
        var request = new CertificateRequest(Edition.CertSubject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(alternativeNames.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid(ServerAuthentication) }, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usages, true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        return request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
    }
}
