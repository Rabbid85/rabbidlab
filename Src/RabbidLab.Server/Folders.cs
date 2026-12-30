namespace RabbidLab.Server;

/// <summary>file and folder names that come out of an imported file, so don't trust them</summary>
public static class Folders
{
    private const string NotAllowed = "<>:\"/\\|?*";
    private const int LongestName = 120;
    private const int LongestFolder = 60;

    public static bool IsName(string name)
    {
        var isEmpty = name.Trim('.', ' ').Length == 0;
        return !isEmpty && name.Length <= LongestName && name[^1] is not ('.' or ' ') && !name.Any(IsBad);
    }

    /// <summary>without what windows doesn't allow, empty when nothing is left</summary>
    public static string Cleaned(string text) => string.Concat(text.Where(letter => !IsBad(letter))).Trim(' ', '.');

    /// <summary>a folder named after a package</summary>
    public static string Name(string text)
    {
        var name = Cleaned(text);
        return name.Length == 0 ? "Package" : name[..Math.Min(name.Length, LongestFolder)].Trim(' ', '.');
    }

    private static bool IsBad(char letter) => char.IsControl(letter) || NotAllowed.Contains(letter);
}
