namespace RabbidLab.Server;

/// <summary>an exported file somebody is importing, and how far everything in it is</summary>
public sealed class TemplateImport
{
    public const string Importing = "busy";
    public const string Imported = "done";
    public const string Failed = "failed";

    public required string Id { get; init; }

    /// <summary>where the server keeps it until it's closed</summary>
    public required string File { get; init; }
    public required string By { get; init; }
    public required DateTimeOffset At { get; init; }
    public required TemplateContents Contents { get; init; }

    /// <summary>hold it for everything below, the import runs next to the requests of the page</summary>
    public Lock Gate { get; } = new();
    public bool Running { get; set; }

    /// <summary>by its key in the file. the note is what's left to do, or why it failed</summary>
    public Dictionary<string, (string State, string? Note)> States { get; } = [];

    /// <summary>what couldn't be set under Settings, Active Directory</summary>
    public List<string> Problems { get; } = [];
}

/// <summary>the keys that were ticked, and the answers by question</summary>
public sealed record TemplateImportForm(List<string>? Picks, Dictionary<string, List<string>>? Answers);

/// <summary>one run of an import. By is the name for the log, Who is checked before a role is made</summary>
public sealed record TemplateImportRun(
    TemplateImport Import,
    TemplateComparison Compared,
    IReadOnlyDictionary<string, List<string>> Answers,
    string By,
    Who Who)
{
    public TemplateContents File => Compared.File;

    public IReadOnlyList<string> Answer(string question) => Answers.GetValueOrDefault(question) ?? [];

    /// <summary>the places in one thing that a question is about</summary>
    public IEnumerable<TemplatePlace> Asked(string question, string key) =>
        File.Asks.Where(asked => asked.Key == question).SelectMany(asked => asked.For).Where(place => place.Of == key);
}
