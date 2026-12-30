using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

public static class SecretText
{
    /// <summary>plain == stops at the first wrong letter, and that can be timed</summary>
    public static bool Same(string one, string other) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(one), Encoding.UTF8.GetBytes(other));

    /// <summary>what gets saved of a token or a code, never the thing itself</summary>
    public static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>the event logs won't take a plain password</summary>
    public static SecureString Secure(string password)
    {
        var secure = new SecureString();
        foreach (var letter in password)
        {
            secure.AppendChar(letter);
        }

        return secure;
    }
}
