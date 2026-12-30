using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>sign-in names are kept as they were typed, so anthony is shown as Anthony. personName in parts.js does the same</summary>
public static partial class PersonName
{
    public static string Shown(string name)
    {
        var account = name[(name.LastIndexOf('\\') + 1)..];
        if (account.Contains('@') || account != account.ToLowerInvariant())
        {
            return name;
        }

        var shown = FirstLetters().Replace(account, letter => letter.Value.ToUpperInvariant());
        return name[..^account.Length] + shown;
    }

    [GeneratedRegex(@"(?<=^|[ ._-])\p{Ll}")]
    private static partial Regex FirstLetters();
}
