using System;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Client;

/// <summary>the code that unlocks uninstalling the client. The computer never gets it, only a check for what somebody typed</summary>
internal static class UninstallCode
{
    // without I, L, O and U, those look like something else
    private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 20;
    private const int GroupLength = 5;
    private const int SaltLength = 16;
    private const int HashLength = 32;

    public static string New()
    {
        var code = new StringBuilder(Length);
        foreach (var random in RandomBytes(Length))
        {
            code.Append(Letters[random % Letters.Length]);
        }

        return code.ToString();
    }

    /// <summary>in groups of five, the way it's read out</summary>
    public static string Show(string code)
    {
        if (code.Length != Length)
        {
            return code;
        }

        var shown = new StringBuilder(code);
        for (var at = Length - GroupLength; at > 0; at -= GroupLength)
        {
            shown.Insert(at, '-');
        }

        return shown.ToString();
    }

    /// <summary>how it was meant, whatever way it was typed</summary>
    public static string Clean(string? typed)
    {
        var code = new StringBuilder();
        foreach (var letter in (typed ?? "").ToUpperInvariant())
        {
            if (letter != '-' && !char.IsWhiteSpace(letter))
            {
                code.Append(DigitFor(letter));
            }
        }

        return code.ToString();
    }

    /// <summary>what the computer gets, the salt and the hash with a colon in between</summary>
    public static string Check(string code)
    {
        var salt = RandomBytes(SaltLength);
        return $"{ToHex(salt)}:{Hash(salt, code)}";
    }

    public static bool Matches(string? typed, string? check)
    {
        var parts = (check ?? "").Split(':');
        var code = Clean(typed);
        if (parts.Length != 2 || parts[0].Length != SaltLength * 2 || parts[1].Length != HashLength * 2 || code.Length != Length)
        {
            return false;
        }

        try
        {
            return IsSame(Hash(FromHex(parts[0]), code), parts[1].ToUpperInvariant());
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static char DigitFor(char letter) => letter switch
    {
        'O' => '0',
        'I' or 'L' => '1',
        _ => letter,
    };

    private static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        using var random = RandomNumberGenerator.Create();
        random.GetBytes(bytes);
        return bytes;
    }

    // takes as long for a wrong one as for the right one
    private static bool IsSame(string one, string other)
    {
        var differences = one.Length ^ other.Length;
        for (var i = 0; i < one.Length && i < other.Length; i++)
        {
            differences |= one[i] ^ other[i];
        }

        return differences == 0;
    }

    private static string Hash(byte[] salt, string code)
    {
        var text = Encoding.ASCII.GetBytes(code);
        var salted = new byte[salt.Length + text.Length];
        salt.CopyTo(salted, 0);
        text.CopyTo(salted, salt.Length);
        using var sha = SHA256.Create();
        return ToHex(sha.ComputeHash(salted));
    }

    private static string ToHex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");

    private static byte[] FromHex(string hex)
    {
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        return bytes;
    }
}
