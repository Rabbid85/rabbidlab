namespace RabbidLab.Server;

/// <summary>somebody signed in, on one browser</summary>
public sealed class Session
{
    public string Id { get; set; } = "";
    public string Username { get; set; } = "";
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";

    /// <summary>the domain, or this computer for a Windows account</summary>
    public string? Domain { get; set; }

    /// <summary>only the ones some role uses</summary>
    public List<string> Groups { get; set; } = [];

    public bool Remembered { get; set; }
    public DateTimeOffset Started { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>the last click, key or scroll. A page that only asks something on its timer isn't that</summary>
    public DateTimeOffset Active { get; set; }

    public DateTimeOffset? Expires { get; set; }
    public string? Address { get; set; }

    /// <summary>the browser, as it calls itself</summary>
    public string? Agent { get; set; }

    /// <summary>the sign-in itself, encrypted</summary>
    public string Ticket { get; set; } = "";
}
