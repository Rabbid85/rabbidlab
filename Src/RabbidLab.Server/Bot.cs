namespace RabbidLab.Server;

public sealed class BotsFile
{
    public List<Bot> Bots { get; set; } = [];
}

/// <summary>one bot as it is saved in bots.json</summary>
public sealed class Bot
{
    public string Id { get; set; } = "";
    public string Platform { get; set; } = Bots.Discord;
    public string Name { get; set; } = "";

    /// <summary>encrypted, and never sent to a browser</summary>
    public string Token { get; set; } = "";

    /// <summary>the server it works in, set once when it is added</summary>
    public string Server { get; set; } = "";
    public string ServerName { get; set; } = "";

    /// <summary>its picture as a data address, null until it has been read</summary>
    public string? Icon { get; set; }

    /// <summary>the address that picture came from</summary>
    public string? IconFrom { get; set; }
    public bool On { get; set; } = true;
    public List<string> Features { get; set; } = [];
    public BotRulesPost Rules { get; set; } = new();
    public BotWelcome Welcome { get; set; } = new();
    public BotTrap Trap { get; set; } = new();

    /// <summary>which channel hears about what, by event</summary>
    public Dictionary<string, string> Tell { get; set; } = [];
    public List<string> CommandsOff { get; set; } = [];
    public List<BotPost> Posts { get; set; } = [];

    /// <summary>what it did, newest first</summary>
    public List<BotLogLine> Log { get; set; } = [];
    public string By { get; set; } = "";
    public DateTime Added { get; set; }
}

/// <summary>a post written here, kept so it can be edited</summary>
public sealed class BotPost
{
    public string Id { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string By { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>the rules post, and whether new members have to agree to it first</summary>
public sealed class BotRulesPost
{
    public string? Channel { get; set; }
    public string? Post { get; set; }

    /// <summary>the rules as they were typed</summary>
    public string Text { get; set; } = "";
    public bool Agree { get; set; }

    /// <summary>the role agreeing gives</summary>
    public string? Role { get; set; }

    /// <summary>channels that named @everyone before Agree was turned on, put back when it goes off</summary>
    public List<string> Opened { get; set; } = [];
}

public sealed record BotLogLine(DateTime At, string By, string Text, string Result = "ok");
