namespace RabbidLab.Updater;

public enum UpdateStatus
{
    /// <summary>nothing newer, or it isn't signed</summary>
    Current,

    /// <summary>installs when somebody chooses it, or by itself once nobody uses the console</summary>
    Available,

    /// <summary>installs once the console has finished starting</summary>
    Waiting,
    Downloading,

    /// <summary>Setup runs and is about to restart the console</summary>
    Installing,

    /// <summary>the message says why</summary>
    Failed,
}

/// <summary>where an update stands, and what to say about it</summary>
public sealed record UpdateState(
    string Version,
    string? Available,
    UpdateStatus Status,
    string Message,
    long? Downloaded = null,
    long? Total = null);
