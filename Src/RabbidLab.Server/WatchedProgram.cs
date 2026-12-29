namespace RabbidLab.Server;

/// <summary>one way to recognize a program, any one of them is enough</summary>
public sealed class WatchMatch
{
    public string By { get; set; } = WatchBy.Name;
    public string Value { get; set; } = "";
}

/// <summary>what a client can recognize a program by</summary>
public static class WatchBy
{
    /// <summary>file name, * and ? work</summary>
    public const string Name = "name";

    /// <summary>original, internal or product name inside the file</summary>
    public const string Inside = "inside";

    /// <summary>who signed it, or the company in the file</summary>
    public const string Publisher = "publisher";

    /// <summary>any text in the file</summary>
    public const string Text = "text";

    /// <summary>SHA-256 of the file</summary>
    public const string Hash = "hash";

    /// <summary>any text in the command line</summary>
    public const string Command = "cmd";

    /// <summary>name under Installed apps</summary>
    public const string Product = "product";

    public static readonly IReadOnlyDictionary<string, string> Words = new Dictionary<string, string>
    {
        [Name] = "File name",
        [Inside] = "Name stored in the file",
        [Publisher] = "Publisher",
        [Text] = "Text inside the file",
        [Hash] = "SHA-256 hash",
        [Command] = "Command line contains",
        [Product] = "Installed app name",
    };
}

/// <summary>a program the clients look for</summary>
public sealed class WatchedProgram
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<WatchMatch> Matches { get; set; } = [];

    /// <summary>only in this group and the ones inside it, null is every computer</summary>
    public string? Group { get; set; }

    // lists from before groups had tiers
    public int? Tier { get; set; }

    /// <summary>when it starts, or was already running</summary>
    public bool Start { get; set; } = true;
    public bool Install { get; set; } = true;

    /// <summary>when its file shows up on the disk</summary>
    public bool Arrive { get; set; } = true;

    /// <summary>end it, and block its file so it can't start again</summary>
    public bool End { get; set; }

    /// <summary>block the computer's network. Never on a domain controller or this server</summary>
    public bool Block { get; set; }
    public bool On { get; set; } = true;

    /// <summary>builtin or new</summary>
    public string From { get; set; } = "new";
    public string By { get; set; } = "";
    public DateTime Changed { get; set; }

    /// <summary>false alarms, the clients leave these alone</summary>
    public List<AllowedProgram> Allowed { get; set; } = [];
}

/// <summary>one exact file or command somebody said is fine</summary>
public sealed class AllowedProgram
{
    public string Id { get; set; } = "";

    /// <summary>only on this one, null is every computer</summary>
    public string? Client { get; set; }
    public string? Computer { get; set; }
    public string Path { get; set; } = "";
    public string? Hash { get; set; }

    /// <summary>set when a word in the command matched, the program itself is probably PowerShell</summary>
    public string? Command { get; set; }
    public string By { get; set; } = "";
    public DateTime At { get; set; }

    // the clients have the same check in WatchAllowed.cs
    public bool Covers(string? path, string? hash, string? command)
    {
        var isSamePath = string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);
        if (Command is not null)
        {
            return isSamePath && Command == command;
        }
        return Hash is null ? isSamePath : string.Equals(Hash, hash, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Windows gives a pid out again, so the start time goes with it</summary>
public sealed record SeenProcess(int Pid, string Started);

/// <summary>a client saw one</summary>
public sealed class Sighting
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public DateTime Last { get; set; }
    public int Times { get; set; } = 1;
    public string Program { get; set; } = "";
    public string ProgramName { get; set; } = "";
    public string Client { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? User { get; set; }

    /// <summary>started, running, installed or arrived</summary>
    public string How { get; set; } = Watching.Started;
    public string? Path { get; set; }
    public string? Command { get; set; }
    public string? Hash { get; set; }

    /// <summary>where a file was downloaded from, if Windows knows</summary>
    public string? Source { get; set; }

    // the match that found it
    public string By { get; set; } = "";
    public string Value { get; set; } = "";
    public bool Ended { get; set; }
    public string? EndProblem { get; set; }
    public bool Blocked { get; set; }

    /// <summary>its file can't be started on that computer anymore</summary>
    public bool FileBlocked { get; set; }

    /// <summary>somebody wanted to end it and it had closed by itself</summary>
    public bool Gone { get; set; }

    /// <summary>empty from clients before 1.1.649</summary>
    public List<SeenProcess> Processes { get; set; } = [];
}

public sealed class WatchFile
{
    public List<WatchedProgram> Programs { get; set; } = [];
    public List<Sighting> Seen { get; set; } = [];

    /// <summary>the presets were added</summary>
    public bool Seeded { get; set; }
}
