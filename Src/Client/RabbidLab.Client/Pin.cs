using System;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Client;

/// <summary>knows the server by its certificate, or by the key in it, which outlives a reissued one</summary>
internal static class Pin
{
    private const byte Sequence = 0x30;
    private const byte Version = 0xA0;

    public static string OfCertificate(byte[] certificate) => Hash(certificate);

    /// <summary>null when the certificate can't be read</summary>
    public static string? OfKey(byte[] certificate) => PublicKeyInfo(certificate) is { } key ? Hash(key) : null;

    /// <summary>true for the certificate's own fingerprint, and for its key's</summary>
    public static bool Matches(byte[] certificate, string fingerprint) =>
        string.Equals(OfCertificate(certificate), fingerprint, StringComparison.OrdinalIgnoreCase)
        || string.Equals(OfKey(certificate), fingerprint, StringComparison.OrdinalIgnoreCase);

    /// <summary>if the server's identity signed this nonce with this TLS key, the way ServerIdentity does</summary>
    public static bool Vouched(string modulus, string exponent, string nonce, string tls, string sig)
    {
        try
        {
            var identity = new RSAParameters
            {
                Modulus = Convert.FromBase64String(modulus),
                Exponent = Convert.FromBase64String(exponent),
            };
            using var rsa = new RSACng();
            rsa.ImportParameters(identity);

            var signed = Encoding.UTF8.GetBytes($"rabbidlab-vouch|{nonce}|{tls.ToUpperInvariant()}");
            return rsa.VerifyData(signed, Convert.FromBase64String(sig), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    private static string Hash(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    // it comes after the version, serial, algorithm, issuer, validity and subject
    private static byte[]? PublicKeyInfo(byte[] der)
    {
        if (!Read(der, 0, out var at, out _) || !Read(der, at, out at, out var partEnd))
        {
            return null;
        }

        // the oldest certificates have no version
        if (at < partEnd && der[at] == Version && !Read(der, at, out _, out at))
        {
            return null;
        }

        for (var skipped = 0; skipped < 5; skipped++)
        {
            if (!Read(der, at, out _, out at))
            {
                return null;
            }
        }

        if (at >= partEnd || der[at] != Sequence || !Read(der, at, out _, out var end) || end > partEnd)
        {
            return null;
        }

        var key = new byte[end - at];
        Buffer.BlockCopy(der, at, key, 0, key.Length);
        return key;
    }

    // one DER value: where its content starts and where it ends. False when these bytes aren't DER
    private static bool Read(byte[] der, int from, out int content, out int end)
    {
        content = 0;
        end = 0;
        if (from < 0 || from + 2 > der.Length)
        {
            return false;
        }

        var at = from + 1;
        long length = der[at];
        at++;
        if (length >= 0x80)
        {
            var count = (int) length & 0x7F;
            if (count is 0 or > 4 || at + count > der.Length)
            {
                return false;
            }

            length = 0;
            for (var i = 0; i < count; i++)
            {
                length = (length << 8) | der[at + i];
            }
            at += count;
        }

        if (at + length > der.Length)
        {
            return false;
        }

        content = at;
        end = at + (int) length;
        return true;
    }
}
