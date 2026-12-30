using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>codes a person reads off one screen and types on another, like K7QD-9MXR-T2HV</summary>
public static class TypedCode
{
    /// <summary>no 0 and O, no 1 and I</summary>
    public const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public const int Length = 12;

    public static string New()
    {
        var letters = RandomNumberGenerator.GetString(Letters, Length);
        return $"{letters[..4]}-{letters[4..8]}-{letters[8..]}";
    }
}
