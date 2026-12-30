using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeNamesCertificate : INamesCertificate
{
    public bool Https { get; set; } = true;

    public X509Certificate2? Current { get; private set; }

    public List<List<string>> Made { get; } = [];

    public NamesCertificates Now => new(null, [], null, [], Current, Current is null ? [] : Made[^1]);

    public X509Certificate2? For(string? name) => name is not null && Current is not null && Made[^1].Contains(name) ? Current : null;

    public bool Good(IReadOnlyList<string> names) => true;

    public NamesCertificates Make(IReadOnlyList<string> names)
    {
        Made.Add([.. names]);
        if (names.Count == 0)
        {
            Current = null;
            return Now;
        }

        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Console addresses", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        Current = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
        return Now;
    }
}
