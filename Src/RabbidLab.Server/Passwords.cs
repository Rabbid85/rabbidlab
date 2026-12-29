using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>random passwords the usual complexity rules accept, without look-alikes like l and 1</summary>
public static class Passwords
{
    private static readonly string[] Sets =
    [
        "ABCDEFGHJKLMNPQRSTUVWXYZ",
        "abcdefghijkmnopqrstuvwxyz",
        "23456789",
        "!#$%*+-=?@^_",
    ];

    public static string Make(int length = 16)
    {
        // one of each kind first, the rest is anything
        var password = Sets.Select(PickFrom).ToList();
        var all = string.Concat(Sets);
        while (password.Count < length)
        {
            password.Add(PickFrom(all));
        }

        var characters = password.ToArray();
        RandomNumberGenerator.Shuffle(characters.AsSpan());
        return new string(characters);
    }

    private static char PickFrom(string characters) => characters[RandomNumberGenerator.GetInt32(characters.Length)];
}
