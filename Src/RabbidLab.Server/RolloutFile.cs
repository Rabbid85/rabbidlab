namespace RabbidLab.Server;

/// <summary>one computer's update to the newest client</summary>
public sealed class RolloutTake
{
    public string Client { get; set; } = "";
    public DateTime Offered { get; set; }

    /// <summary>when it first checked in with the new client</summary>
    public DateTime? On { get; set; }

    /// <summary>still there half an hour after it got the new client</summary>
    public bool Steady { get; set; }

    /// <summary>it went back to the client it had</summary>
    public bool Back { get; set; }

    /// <summary>somebody used Update the client on it</summary>
    public bool Asked { get; set; }
}

public sealed class RolloutFile
{
    /// <summary>the client version this is about, a newer one starts over</summary>
    public string? Version { get; set; }

    /// <summary>when the rest of the workstations may update, null while the first ones are still trying it</summary>
    public DateTime? RestAt { get; set; }

    public List<RolloutTake> Takes { get; set; } = [];

    /// <summary>computers went missing and that's already in the log</summary>
    public bool Told { get; set; }
}
