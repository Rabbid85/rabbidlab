using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

/// <summary>Signed is from this install's own CA, for names it may sign. Local is self-signed and only trusted on this computer</summary>
public sealed record NamesCertificates(
    X509Certificate2? Authority,
    IReadOnlyList<string> LimitedTo,
    X509Certificate2? Signed,
    IReadOnlyList<string> SignedNames,
    X509Certificate2? Local,
    IReadOnlyList<string> LocalNames)
{
    public static readonly NamesCertificates None = new(null, [], null, [], null, []);
}

/// <summary>certificates for added console addresses. The console's own never changes, clients pin it, so these are extra</summary>
public interface INamesCertificate
{
    bool Https { get; }

    NamesCertificates Now { get; }

    /// <summary>what to show a browser that asked for this name, null for the console's own certificate</summary>
    X509Certificate2? For(string? name);

    /// <summary>they cover exactly these names and aren't about to expire</summary>
    bool Good(IReadOnlyList<string> names);

    /// <summary>keeps the ones that are still fine, no names takes them away</summary>
    NamesCertificates Make(IReadOnlyList<string> names);
}

/// <summary>no certificate store in Docker, so no certificates for added names either</summary>
public sealed class NoNamesCertificate : INamesCertificate
{
    public bool Https => false;

    public NamesCertificates Now => NamesCertificates.None;

    public X509Certificate2? For(string? name) => null;

    public bool Good(IReadOnlyList<string> names) => true;

    public NamesCertificates Make(IReadOnlyList<string> names) => NamesCertificates.None;
}
