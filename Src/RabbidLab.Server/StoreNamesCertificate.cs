using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

/// <summary>where the certificates, their key and their trust are kept. A test brings its own</summary>
public sealed record NamesCertificatePlaces(
    string Folder,
    bool Machine,
    Action<X509Certificate2> Trust,
    Action<string> Distrust,
    string? KeyName = null);

/// <summary>names in the domain get one certificate from a CA made for this install, the rest a self-signed one</summary>
[SupportedOSPlatform("windows")]
public sealed class StoreNamesCertificate(
    Func<X509Certificate2?> own,
    Func<string?> domain,
    NamesCertificatePlaces places,
    TimeProvider clock) : INamesCertificate
{
    public const string AuthorityFile = "console-ca.cer";
    public const string SignedFile = "console-names.cer";
    public const string LocalFile = "console-names-local.cer";

    // made again this long before they expire
    private static readonly TimeSpan Early = TimeSpan.FromDays(60);

    private readonly Lock gate = new();
    private volatile Served? served;

    private sealed record Served(NamesCertificates Shown, Dictionary<string, X509Certificate2> ByName);

    private sealed record Signer(X509Certificate2 Authority, RSA Key);

    public StoreNamesCertificate(IConfiguration config, string folder, Func<string?> domain)
        : this(
            () => ClientFiles.Certificate(config),
            domain,
            new NamesCertificatePlaces(folder, true, MachineCertificates.Trust, MachineCertificates.Distrust),
            TimeProvider.System)
    {
    }

    /// <summary>the authority's key in the computer's key store, the uninstaller deletes it by this name</summary>
    public static string KeyName => $"{Product.Name} console addresses";

    public bool Https => own() is not null;

    public NamesCertificates Now => Current().Shown;

    public X509Certificate2? For(string? name) =>
        name is not null && Current().ByName.TryGetValue(name.TrimEnd('.'), out var cert) ? cert : null;

    public bool Good(IReadOnlyList<string> names)
    {
        lock (gate)
        {
            if (own() is not { } console)
            {
                return true;
            }

            var now = Current().Shown;
            var limits = now.Authority is null ? NewLimits() : now.LimitedTo;
            List<string> signedNames = [.. names.Where(n => NameCerts.Within(n, limits))];
            List<string> localNames = [.. names.Except(signedNames)];
            var at = clock.GetUtcNow();
            return Fits(now.Signed, signedNames, console, at)
                && Fits(now.Local, localNames, console, at)
                && !(places.Machine && MachineCertificates.HasOldOnes(KeyName));
        }
    }

    public NamesCertificates Make(IReadOnlyList<string> names)
    {
        lock (gate)
        {
            if (own() is not { } console)
            {
                served = Serve(NamesCertificates.None);
                return NamesCertificates.None;
            }

            var before = Current().Shown;
            var at = clock.GetUtcNow();
            var signer = FindSigner(before.Authority, at);
            try
            {
                var limits = signer is null ? NewLimits() : NameCerts.LimitedTo(signer.Authority);
                List<string> signedNames = [.. names.Where(n => NameCerts.Within(n, limits))];
                List<string> localNames = [.. names.Except(signedNames)];

                var signed = before.Signed;
                if (signedNames.Count == 0)
                {
                    signed = null;
                    Delete(SignedFile);
                }
                else if (!Fits(signed, signedNames, console, at) || !IsFrom(signed!, signer))
                {
                    signer ??= NewSigner(limits, at, before.Authority);
                    signed = Sign(signer, signedNames, console, at);
                }

                var local = before.Local;
                if (localNames.Count == 0 || !Fits(local, localNames, console, at))
                {
                    local = ReplaceLocal(local, localNames, console, at);
                }

                if (places.Machine)
                {
                    MachineCertificates.RemoveOldOnes(KeyName, console, places.Distrust);
                }

                var made = new NamesCertificates(
                    signer?.Authority ?? before.Authority,
                    signer is null ? before.LimitedTo : limits,
                    signed,
                    signed is null ? [] : signedNames,
                    local,
                    local is null ? [] : localNames);
                served = Serve(made);
                return made;
            }
            finally
            {
                signer?.Key.Dispose();
            }
        }
    }

    private Served Current()
    {
        if (served is { } known)
        {
            return known;
        }

        lock (gate)
        {
            return served ??= Serve(Load());
        }
    }

    private NamesCertificates Load()
    {
        if (own() is not { } console)
        {
            return NamesCertificates.None;
        }

        var authority = Read(AuthorityFile);
        var signed = WithKey(Read(SignedFile), console);
        var local = WithKey(Read(LocalFile), console);
        return new NamesCertificates(
            authority,
            authority is null ? [] : NameCerts.LimitedTo(authority),
            signed,
            signed is null ? [] : NameCerts.Names(signed),
            local,
            local is null ? [] : NameCerts.Names(local));
    }

    // null when it expired or the console has another key now, it's made again then
    private X509Certificate2? WithKey(X509Certificate2? cert, X509Certificate2 console)
    {
        if (cert is null || cert.NotAfter < clock.GetLocalNow().DateTime)
        {
            return null;
        }

        try
        {
            return NameCerts.WithKey(cert, console);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // a name in both gets the signed one
    private static Served Serve(NamesCertificates shown)
    {
        var byName = new Dictionary<string, X509Certificate2>(StringComparer.OrdinalIgnoreCase);
        if (shown.Local is { } local)
        {
            foreach (var name in shown.LocalNames)
            {
                byName[name] = local;
            }
        }

        if (shown.Signed is { } signed)
        {
            foreach (var name in shown.SignedNames)
            {
                byName[name] = signed;
            }
        }

        return new Served(shown, byName);
    }

    private static bool Fits(X509Certificate2? cert, List<string> names, X509Certificate2 console, DateTimeOffset at)
    {
        if (cert is null || names.Count == 0)
        {
            return cert is null && names.Count == 0;
        }

        return NameCerts.SameKey(cert, console)
            && cert.NotAfter > at.Add(Early).LocalDateTime
            && new HashSet<string>(NameCerts.Names(cert), StringComparer.OrdinalIgnoreCase).SetEquals(names);
    }

    private static bool IsFrom(X509Certificate2 cert, Signer? signer) =>
        signer is null || cert.IssuerName.RawData.AsSpan().SequenceEqual(signer.Authority.SubjectName.RawData);

    // what a new CA may sign for, outside a domain there is none
    private List<string> NewLimits() =>
        domain() is { Length: > 0 } name ? [name.ToLowerInvariant(), Environment.MachineName.ToLowerInvariant()] : [];

    private X509Certificate2? Sign(Signer signer, List<string> names, X509Certificate2 console, DateTimeOffset at)
    {
        DateTimeOffset authorityEnds = signer.Authority.NotAfter;
        var until = at.AddYears(2) < authorityEnds ? at.AddYears(2) : authorityEnds;
        var wanted = new ServerCert(console, "Console addresses", names, new CertDates(at.AddDays(-1), until));
        using var made = NameCerts.Sign(signer.Authority, signer.Key, wanted);
        Save(SignedFile, made.RawData);
        return NameCerts.WithKey(made, console);
    }

    private X509Certificate2? ReplaceLocal(X509Certificate2? last, List<string> names, X509Certificate2 console, DateTimeOffset at)
    {
        // an expired one isn't served anymore but its file still says what to stop trusting
        last ??= Read(LocalFile);
        if (last is not null)
        {
            places.Distrust(last.Thumbprint);
        }

        Delete(LocalFile);
        if (names.Count == 0)
        {
            return null;
        }

        var dates = new CertDates(at.AddDays(-1), at.AddYears(5));
        using var made = NameCerts.SelfSigned(new ServerCert(console, "Console addresses (this computer)", names, dates));
        Save(LocalFile, made.RawData);
        places.Trust(made);
        return NameCerts.WithKey(made, console);
    }

    // null when the key is gone, isn't the one in the certificate, or the certificate is about to expire
    private Signer? FindSigner(X509Certificate2? authority, DateTimeOffset at)
    {
        if (authority is null || authority.NotAfter < at.Add(Early))
        {
            return null;
        }

        try
        {
            if (!KeyStore.Exists(AuthorityKeyName, places.Machine))
            {
                return null;
            }

            var key = new RSACng(KeyStore.Open(AuthorityKeyName, places.Machine));
            if (key.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(authority.PublicKey.ExportSubjectPublicKeyInfo()))
            {
                return new Signer(authority, key);
            }

            key.Dispose();
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // a new CA with a new key, trusted here in place of the last one
    private Signer NewSigner(List<string> limits, DateTimeOffset at, X509Certificate2? last)
    {
        var key = new RSACng(KeyStore.Create(AuthorityKeyName, places.Machine));
        try
        {
            var title = $"{Product.Name} certificate authority ({Environment.MachineName})";
            var authority = NameCerts.Authority(title, key, limits, new CertDates(at.AddDays(-1), at.AddYears(10)));
            Save(AuthorityFile, authority.RawData);
            if (last is not null)
            {
                places.Distrust(last.Thumbprint);
            }

            places.Trust(authority);
            return new Signer(authority, key);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private string AuthorityKeyName => places.KeyName ?? KeyName;

    private X509Certificate2? Read(string name)
    {
        try
        {
            var path = Path.Combine(places.Folder, name);
            return File.Exists(path) ? X509CertificateLoader.LoadCertificate(File.ReadAllBytes(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    private void Save(string name, byte[] certificate)
    {
        var path = Path.Combine(places.Folder, name);
        File.WriteAllBytes(path + ".tmp", certificate);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private void Delete(string name) => File.Delete(Path.Combine(places.Folder, name));
}
