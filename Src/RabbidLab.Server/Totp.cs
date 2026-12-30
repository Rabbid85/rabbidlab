using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>the six digits out of an authenticator app (RFC 6238), a new code every 30 seconds</summary>
public static class Totp
{
    public const int Digits = 6;
    private const int Period = 30;

    // base32, the apps want a typed key like that
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Encode(RandomNumberGenerator.GetBytes(20));

    /// <summary>which 30 seconds a moment is in</summary>
    public static long Step(DateTimeOffset at) => at.ToUnixTimeSeconds() / Period;

    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
#pragma warning disable CA5350 // the apps only do SHA-1, and it's still fine for this
        HMACSHA1.HashData(Decode(secret), counter, hash);
#pragma warning restore CA5350
        var at = hash[19] & 0xF;
        var number = (BinaryPrimitives.ReadInt32BigEndian(hash[at..]) & 0x7FFFFFFF) % 1_000_000;
        return number.ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>the step a code is for, null when it's wrong. One step early or late counts too, phones aren't on time either</summary>
    public static long? Match(string secret, string? code, DateTimeOffset now)
    {
        var typed = string.Concat((code ?? "").Where(char.IsAsciiDigit));
        if (typed.Length != Digits)
        {
            return null;
        }

        // all three are compared every time, so how long it takes says nothing
        long? found = null;
        var current = Step(now);
        foreach (var step in new[] { current, current - 1, current + 1 })
        {
            if (SecretText.Same(Code(secret, step), typed))
            {
                found ??= step;
            }
        }

        return found;
    }

    /// <summary>what's in the QR code</summary>
    public static string Uri(string issuer, string account, string secret)
    {
        var name = System.Uri.EscapeDataString(issuer);
        var label = $"{name}:{System.Uri.EscapeDataString(account)}";
        return $"otpauth://totp/{label}?secret={secret}&issuer={name}&algorithm=SHA1&digits={Digits}&period={Period}";
    }

    public static string Encode(ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder();
        var buffer = 0;
        var bits = 0;
        foreach (var part in bytes)
        {
            buffer = (buffer << 8) | part;
            bits += 8;
            while (bits >= 5)
            {
                text.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return text.ToString();
    }

    public static byte[] Decode(string secret)
    {
        var bytes = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var letter in secret.ToUpperInvariant())
        {
            // spaces and padding
            var value = Alphabet.IndexOf(letter);
            if (value < 0)
            {
                continue;
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte) ((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return [.. bytes];
    }
}
