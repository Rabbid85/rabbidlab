using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

public sealed class IdentityFile
{
    /// <summary>The identity's private key as PKCS#8, encrypted with this server's data protection keys.</summary>
    public string Key { get; set; } = "";
    public DateTime Made { get; set; }
}

/// <summary>The server's identity: its own key pair, separate from the HTTPS cert, in identity.json. When the cert key changes, the server signs the new key with this one and clients accept it unattended (the client's Agent.cs).</summary>
public sealed class ServerIdentity(DataFolder folder, IDataProtectionProvider protection)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<IdentityFile> file = folder.Json<IdentityFile>("identity.json", Json);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.ServerIdentity");
    private RSA? key;

    /// <summary>What gets signed, so the signature is useless for anything else: the client's nonce and the TLS key being vouched for.</summary>
    public static byte[] Message(string nonce, string tlsKey) => Encoding.UTF8.GetBytes($"rabbidlab-vouch|{nonce}|{tlsKey.ToUpperInvariant()}");

    private RSA Key()
    {
        lock (file.Gate)
        {
            if (key is not null)
            {
                return key;
            }
            var f = file.Read();
            var rsa = RSA.Create();
            if (f.Key.Length > 0)
            {
                rsa.ImportPkcs8PrivateKey(protector.Unprotect(Convert.FromBase64String(f.Key)), out _);
            }
            else
            {
                rsa.KeySize = 3072;
                file.Save(new IdentityFile { Key = Convert.ToBase64String(protector.Protect(rsa.ExportPkcs8PrivateKey())), Made = DateTime.UtcNow });
            }
            return key = rsa;
        }
    }

    /// <summary>The whole key (PKCS#8), for the recovery file: with it another server is this one to every client.</summary>
    public byte[] Export() => Key().ExportPkcs8PrivateKey();

    /// <summary>Replaces this server's identity with the one from a recovery file, so the lost server's clients trust this one.</summary>
    public void Replace(byte[] pkcs8)
    {
        lock (file.Gate)
        {
            var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(pkcs8, out _);
            file.Save(new IdentityFile { Key = Convert.ToBase64String(protector.Protect(pkcs8)), Made = DateTime.UtcNow });
            key?.Dispose();
            key = rsa;
        }
    }

    /// <summary>The public half as clients keep it: modulus and exponent, base64.</summary>
    public (string Modulus, string Exponent) Public()
    {
        var p = Key().ExportParameters(false);
        return (Convert.ToBase64String(p.Modulus!), Convert.ToBase64String(p.Exponent!));
    }

    /// <summary>The signature over a client's number and the HTTPS key it was shown, with SHA-256 and PKCS#1 v1.5.</summary>
    public string Sign(string nonce, string tlsKey) =>
        Convert.ToBase64String(Key().SignData(Message(nonce, tlsKey), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
}
