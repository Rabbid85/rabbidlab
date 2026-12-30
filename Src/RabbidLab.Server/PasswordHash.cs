using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>pbkdf2-sha256:rounds:salt:hash, that's all we ever keep of a password</summary>
internal static class PasswordHash
{
    // what OWASP says for SHA-256
    private const int Rounds = 600_000;
    private const string Kind = "pbkdf2-sha256";

    /// <summary>for a name that doesn't exist, checking that one has to take just as long</summary>
    public static readonly string Nobody = Make(Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)));

    public static string Make(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Hash(password, salt, Rounds, 32);
        return $"{Kind}:{Rounds}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Matches(string password, string stored)
    {
        var parts = stored.Split(':');
        if (parts.Length != 4 || parts[0] != Kind || !int.TryParse(parts[1], out var rounds))
        {
            return false;
        }

        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Hash(password, salt, rounds, expected.Length);

        // an old one has fewer rounds, and nobody should be able to tell from how fast it is
        if (rounds is > 0 and < Rounds)
        {
            Hash(password, salt, Rounds - rounds, expected.Length);
        }

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>made with fewer rounds than we do now</summary>
    public static bool IsWeak(string stored) =>
        stored.Split(':') is not { Length: 4 } parts || !int.TryParse(parts[1], out var rounds) || rounds < Rounds;

    private static byte[] Hash(string password, byte[] salt, int rounds, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA256, length);
}
