using System.Security.Cryptography;

namespace RabbidLab.Server;

public static class Ids
{
    /// <summary>random id for anything we save, 16 hex letters</summary>
    public static string New() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
}
