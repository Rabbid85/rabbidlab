using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

public static class SecretText
{
    /// <summary>plain == stops at the first wrong letter, and that can be timed</summary>
    public static bool Same(string one, string other) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(one), Encoding.UTF8.GetBytes(other));
}
