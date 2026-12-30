using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

public sealed record CertDates(DateTimeOffset From, DateTimeOffset Until);

/// <summary>a server certificate to make, Own is the console's certificate and its key goes in</summary>
public sealed record ServerCert(X509Certificate2 Own, string Title, IReadOnlyList<string> Names, CertDates Dates);

/// <summary>makes the certificates for added console addresses. They all have the console's own key, that's what clients pin</summary>
public static class NameCerts
{
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
    private const string NameConstraints = "2.5.29.30";
    private const string RsaKey = "1.2.840.113549.1.1.1";

    /// <summary>SHA-256 of the public key, the way browsers show it</summary>
    public static string KeyFingerprint(X509Certificate2 cert) =>
        Convert.ToHexString(SHA256.HashData(cert.PublicKey.ExportSubjectPublicKeyInfo()));

    public static bool SameKey(X509Certificate2 a, X509Certificate2 b) =>
        a.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(b.PublicKey.ExportSubjectPublicKeyInfo());

    /// <summary>lab.contoso.com is within contoso.com, lab isn't</summary>
    public static bool Within(string name, IEnumerable<string> limits) =>
        limits.Any(l => name.Equals(l, StringComparison.OrdinalIgnoreCase) || name.EndsWith("." + l, StringComparison.OrdinalIgnoreCase));

    public static List<string> Names(X509Certificate2 cert) =>
        [.. cert.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(e => e.EnumerateDnsNames())];

    /// <summary>a CA that can only sign server certificates for these names and what's under them, never for an IP</summary>
    public static X509Certificate2 Authority(string title, RSA key, IReadOnlyList<string> limitedTo, CertDates dates)
    {
        var request = new CertificateRequest(CommonName(title), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var extensions = request.CertificateExtensions;
        extensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        extensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        extensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthentication)], false));
        extensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        extensions.Add(new X509Extension(NameConstraints, WriteLimits(limitedTo), critical: true));

        // the key stays where it is, so it's loaded again without it
        using var made = request.CreateSelfSigned(dates.From, dates.Until);
        return X509CertificateLoader.LoadCertificate(made.RawData);
    }

    public static X509Certificate2 Sign(X509Certificate2 authority, RSA authorityKey, ServerCert wanted)
    {
        var request = new CertificateRequest(CommonName(wanted.Title), wanted.Own.PublicKey, HashAlgorithmName.SHA256);
        AddServerExtensions(request, wanted);
        if (authority.Extensions.OfType<X509SubjectKeyIdentifierExtension>().FirstOrDefault() is { } authorityId)
        {
            request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier(authorityId));
        }

        // a serial has to be a positive number
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] = (byte) ((serial[0] & 0x7F) | 0x01);

        var signer = X509SignatureGenerator.CreateForRSA(authorityKey, RSASignaturePadding.Pkcs1);
        return request.Create(authority.SubjectName, signer, wanted.Dates.From, wanted.Dates.Until, serial);
    }

    public static X509Certificate2 SelfSigned(ServerCert wanted)
    {
        var subject = CommonName(wanted.Title);
        using var rsa = wanted.Own.GetRSAPrivateKey();
        using var ecdsa = rsa is null ? wanted.Own.GetECDsaPrivateKey() : null;
        if (rsa is null && ecdsa is null)
        {
            throw new CryptographicException("The console's certificate has no RSA or ECDSA key.");
        }

        var request = rsa is not null
            ? new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new CertificateRequest(subject, ecdsa!, HashAlgorithmName.SHA256);
        AddServerExtensions(request, wanted);

        using var made = request.CreateSelfSigned(wanted.Dates.From, wanted.Dates.Until);
        return X509CertificateLoader.LoadCertificate(made.RawData);
    }

    /// <summary>the certificate with the console's private key so it can be served, null when it was made for another key</summary>
    public static X509Certificate2? WithKey(X509Certificate2 cert, X509Certificate2 own)
    {
        if (!SameKey(cert, own))
        {
            return null;
        }

        using var rsa = own.GetRSAPrivateKey();
        if (rsa is not null)
        {
            return cert.CopyWithPrivateKey(rsa);
        }

        using var ecdsa = own.GetECDsaPrivateKey();
        return ecdsa is null ? null : cert.CopyWithPrivateKey(ecdsa);
    }

    /// <summary>the names an authority may sign for, none when it isn't one of ours</summary>
    public static List<string> LimitedTo(X509Certificate2 authority)
    {
        if (authority.Extensions[NameConstraints] is not { } constraints)
        {
            return [];
        }

        try
        {
            return ReadLimits(constraints.RawData);
        }
        catch (AsnContentException)
        {
            return [];
        }
    }

    private static List<string> ReadLimits(byte[] constraints)
    {
        var names = new List<string>();
        var permitted = new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true);
        var dnsName = new Asn1Tag(TagClass.ContextSpecific, 2);
        var reader = new AsnReader(constraints, AsnEncodingRules.DER).ReadSequence();
        if (!reader.HasData || !reader.PeekTag().HasSameClassAndValue(permitted))
        {
            return names;
        }

        var subtrees = reader.ReadSequence(permitted);
        while (subtrees.HasData)
        {
            var subtree = subtrees.ReadSequence();
            if (subtree.PeekTag().HasSameClassAndValue(dnsName))
            {
                names.Add(subtree.ReadCharacterString(UniversalTagNumber.IA5String, dnsName));
            }
        }

        return names;
    }

    private static byte[] WriteLimits(IReadOnlyList<string> names)
    {
        var permitted = new Asn1Tag(TagClass.ContextSpecific, 0);
        var excluded = new Asn1Tag(TagClass.ContextSpecific, 1);
        var dnsName = new Asn1Tag(TagClass.ContextSpecific, 2);
        var ipAddress = new Asn1Tag(TagClass.ContextSpecific, 7);
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence(permitted))
            {
                foreach (var name in names)
                {
                    using (writer.PushSequence())
                    {
                        writer.WriteCharacterString(UniversalTagNumber.IA5String, name, dnsName);
                    }
                }
            }

            using (writer.PushSequence(excluded))
            {
                // 0.0.0.0/0 and ::/0
                foreach (var everyAddress in new[] { new byte[8], new byte[32] })
                {
                    using (writer.PushSequence())
                    {
                        writer.WriteOctetString(everyAddress, ipAddress);
                    }
                }
            }
        }

        return writer.Encode();
    }

    private static X500DistinguishedName CommonName(string title)
    {
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName(title);
        return subject.Build();
    }

    private static void AddServerExtensions(CertificateRequest request, ServerCert wanted)
    {
        var alternativeNames = new SubjectAlternativeNameBuilder();
        foreach (var name in wanted.Names)
        {
            alternativeNames.AddDnsName(name);
        }

        var usage = X509KeyUsageFlags.DigitalSignature;
        if (wanted.Own.PublicKey.Oid.Value == RsaKey)
        {
            usage |= X509KeyUsageFlags.KeyEncipherment;
        }

        var extensions = request.CertificateExtensions;
        extensions.Add(alternativeNames.Build());
        extensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthentication)], false));
        extensions.Add(new X509KeyUsageExtension(usage, true));
        extensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        extensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
    }
}
