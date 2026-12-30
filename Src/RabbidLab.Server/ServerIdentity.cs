using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>identity.json</summary>
public sealed class IdentityFile
{
    /// <summary>the private key as PKCS#8, only this server can decrypt it</summary>
    public string Key { get; set; } = "";
    public DateTime Made { get; set; }
}

/// <summary>a key pair of our own next to the HTTPS one. When that one changes this one signs the new key, and clients take it without anybody touching them</summary>
public sealed class ServerIdentity(DataFolder folder, IDataProtectionProvider protection)
{
    private const int KeyBits = 3072;

    private readonly JsonFile<IdentityFile> file = folder.Json<IdentityFile>("identity.json", JsonStyle.Indented);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.ServerIdentity");
    private RSA? key;

    /// <summary>with the client's nonce and our own prefix, so the signature is no good for anything else</summary>
    public static byte[] Message(string nonce, string tlsKey) => Encoding.UTF8.GetBytes($"rabbidlab-vouch|{nonce}|{tlsKey.ToUpperInvariant()}");

    /// <summary>for the recovery file. Whoever has it is this server to every client</summary>
    public byte[] Export() => Key().ExportPkcs8PrivateKey();

    /// <summary>takes over the lost server's key from its recovery file, so its clients trust this one</summary>
    public void Replace(byte[] pkcs8)
    {
        lock (file.Gate)
        {
            var replacement = Import(pkcs8);
            Save(pkcs8);
            key?.Dispose();
            key = replacement;
        }
    }

    /// <summary>base64, the way clients keep it</summary>
    public (string Modulus, string Exponent) Public()
    {
        var parameters = Key().ExportParameters(false);
        return (Convert.ToBase64String(parameters.Modulus!), Convert.ToBase64String(parameters.Exponent!));
    }

    public string Sign(string nonce, string tlsKey)
    {
        var signature = Key().SignData(Message(nonce, tlsKey), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Convert.ToBase64String(signature);
    }

    private RSA Key()
    {
        lock (file.Gate)
        {
            key ??= Load() ?? Create();
            return key;
        }
    }

    private RSA? Load()
    {
        var saved = file.Read().Key;
        return saved.Length == 0 ? null : Import(protector.Unprotect(Convert.FromBase64String(saved)));
    }

    private RSA Create()
    {
        var created = RSA.Create(KeyBits);
        Save(created.ExportPkcs8PrivateKey());
        return created;
    }

    private static RSA Import(byte[] pkcs8)
    {
        var imported = RSA.Create();
        imported.ImportPkcs8PrivateKey(pkcs8, out _);
        return imported;
    }

    private void Save(byte[] pkcs8) => file.Save(new IdentityFile
    {
        Key = Convert.ToBase64String(protector.Protect(pkcs8)),
        Made = DateTime.UtcNow,
    });
}
