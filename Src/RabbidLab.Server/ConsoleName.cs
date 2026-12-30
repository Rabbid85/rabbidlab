namespace RabbidLab.Server;

/// <summary>an address added in Settings, Name as typed (lab) and Full with the domain (lab.contoso.com)</summary>
public sealed class ConsoleName
{
    public string Name { get; set; } = "";
    public string Full { get; set; } = "";

    /// <summary>where we added its alias, null when we didn't</summary>
    public string? Zone { get; set; }
    public string? Server { get; set; }
    public string? Target { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    internal DnsAlias? Alias() =>
        Zone is not null && Server is not null && Target is not null ? new DnsAlias(Full, Zone, Server, Target) : null;
}

public sealed class ConsoleNamesFile
{
    public List<ConsoleName> Names { get; set; } = [];

    /// <summary>this computer's own addresses taken off the list, the console still answers there</summary>
    public List<string> Hidden { get; set; } = [];
}

/// <summary>Dns means its alias is added or taken out too, with the account typed</summary>
public sealed record NameForm(string? Name, bool Dns = false, string? Username = null, string? Password = null);

/// <summary>one thing that was done, or something to know about it</summary>
public sealed record NameStep(bool Ok, string Title, string Text);

public sealed record NameChange(string Full, List<NameStep> Steps);
