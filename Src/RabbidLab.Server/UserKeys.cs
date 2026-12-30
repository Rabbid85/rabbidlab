using System.Text.RegularExpressions;

namespace RabbidLab.Server;

public sealed class KeysFile
{
    public Dictionary<string, Dictionary<string, string>> People { get; set; } = [];
}

/// <summary>keys.json: the letter after G for each page, for each person. a page without one uses its default</summary>
public sealed partial class UserKeys(DataFolder folder)
{
    public const int Most = 40;
    private const string NoShortcut = "-";
    private readonly JsonFile<KeysFile> file = folder.Json<KeysFile>("keys.json", JsonStyle.Indented);

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$")]
    private static partial Regex PageKey();

    // a local and a domain account can have the same name. a preview keeps its own, by person or role
    public static string PersonOf(Who who)
    {
        if (who.As is not { } seen)
        {
            return $"{who.Source}:{who.Username}".ToLowerInvariant();
        }
        return seen.Person is { } person ? PersonOf(person) : $"role:{seen.Role}";
    }

    public Dictionary<string, string> Of(string person)
    {
        lock (file.Gate)
        {
            return file.Read().People.TryGetValue(person, out var letters) ? new(letters) : [];
        }
    }

    public Dictionary<string, string> Set(string person, Dictionary<string, string>? wanted)
    {
        var letters = Checked(wanted ?? []);

        lock (file.Gate)
        {
            file.Save(new KeysFile { People = new(file.Read().People) { [person] = letters } });
        }
        return letters;
    }

    public void Reset(string person)
    {
        lock (file.Gate)
        {
            var people = new Dictionary<string, Dictionary<string, string>>(file.Read().People);
            if (people.Remove(person))
            {
                file.Save(new KeysFile { People = people });
            }
        }
    }

    private static Dictionary<string, string> Checked(Dictionary<string, string> wanted)
    {
        var letters = new Dictionary<string, string>();
        foreach (var (page, typed) in wanted)
        {
            if (!PageKey().IsMatch(page))
            {
                throw new ToolProblem("That is not a page that has a shortcut.");
            }

            var letter = LetterOf(typed);
            if (letter != NoShortcut && letters.ContainsValue(letter))
            {
                throw new ToolProblem($"G then {letter.ToUpperInvariant()} is set for two pages. Give each page its own letter.");
            }
            letters[page] = letter;
        }

        if (letters.Count > Most)
        {
            throw new ToolProblem($"Up to {Most} shortcuts can be kept.");
        }
        return letters;
    }

    private static string LetterOf(string? typed)
    {
        var letter = (typed ?? "").Trim().ToLowerInvariant();
        if (letter is "" or NoShortcut)
        {
            return NoShortcut;
        }

        if (letter.Length != 1 || !char.IsAsciiLetterOrDigit(letter[0]))
        {
            throw new ToolProblem("Use one letter or digit for each page.");
        }
        return letter;
    }
}
