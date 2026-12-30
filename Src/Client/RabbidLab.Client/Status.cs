using System;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

/// <summary>how the last check-in went, saved by the service for the tray. Every user can read it, so nothing secret goes in</summary>
[DataContract]
internal sealed class Status
{
    public const string Starting = "starting";
    public const string NoServer = "no-server";
    public const string Refused = "refused";
    public const string Waiting = "waiting";
    public const string Connected = "connected";
    public const string Unreachable = "unreachable";
    public const string Removed = "removed";
    public const string Rejected = "rejected";
    public const string IdentityUnreadable = "identity-unreadable";

    /// <summary>uninstalling was allowed here with the code, not by the server</summary>
    public const string ByCode = "code";

    /// <summary>uninstalling is allowed because the server was gone for too long</summary>
    public const string ByOffline = "offline";

    [DataMember(Name = "state")]
    public string State { get; set; } = Starting;

    [DataMember(Name = "server")]
    public string? Server { get; set; }

    [DataMember(Name = "computer")]
    public string Computer { get; set; } = Environment.MachineName;

    [DataMember(Name = "version")]
    public string Version { get; set; } = Agent.Version;

    /// <summary>the client version the server has, not the server's own</summary>
    [DataMember(Name = "serverVersion")]
    public string? ServerVersion { get; set; }

    [DataMember(Name = "checkedIn")]
    public DateTime? CheckedIn { get; set; }

    [DataMember(Name = "problem")]
    public string? Problem { get; set; }

    /// <summary>who is signed in to Windows</summary>
    [DataMember(Name = "user")]
    public string? User { get; set; }

    /// <summary>if it can't be uninstalled until the server allows it</summary>
    [DataMember(Name = "locked")]
    public bool Locked { get; set; }

    [DataMember(Name = "removalUntil")]
    public DateTime? RemovalUntil { get; set; }

    [DataMember(Name = "unlocked")]
    public string? Unlocked { get; set; }

    [DataMember(Name = "waitingSince")]
    public DateTime? WaitingSince { get; set; }

    [DataMember(Name = "lab")]
    public LabLook? Lab { get; set; }

    [DataMember(Name = "help")]
    public HelpLook? Help { get; set; }

    [DataMember(Name = "maker")]
    public string? Maker { get; set; }

    [DataMember(Name = "model")]
    public string? Model { get; set; }

    [DataMember(Name = "serial")]
    public string? Serial { get; set; }

    /// <summary>when the service checks in next, the window's ring counts down to it</summary>
    [DataMember(Name = "next")]
    public DateTime? Next { get; set; }

    /// <summary>this computer's ID on the server, never its secret</summary>
    [DataMember(Name = "id")]
    public string? Id { get; set; }

    [DataMember(Name = "installed")]
    public DateTime? Installed { get; set; }

    [DataMember(Name = "updated")]
    public DateTime? Updated { get; set; }

    [DataMember(Name = "serviceStarted")]
    public DateTime? ServiceStarted { get; set; }

    /// <summary>if the network block is on</summary>
    [DataMember(Name = "blocked")]
    public bool Blocked { get; set; }

    [DataMember(Name = "blockedSince")]
    public DateTime? BlockedSince { get; set; }

    /// <summary>if a local administrator may end the block, after a day without the server</summary>
    [DataMember(Name = "adminUnblock")]
    public bool AdminUnblock { get; set; }

    /// <summary>the server's name without the port</summary>
    public string Host => Uri.TryCreate(Server, UriKind.Absolute, out var address) ? address.Host : Server ?? "the server";

    private static string FilePath => Folder.File("status.json");

    /// <summary>how long until the next check-in. The open orders request keeps it online in between</summary>
    public static TimeSpan Every(string state) => state switch
    {
        Connected or Refused => TimeSpan.FromMinutes(5),

        // in case somebody allows it after all
        Rejected => TimeSpan.FromDays(1),
        _ => TimeSpan.FromMinutes(1),
    };

    /// <summary>a few words for the tray icon and the console</summary>
    public string Describe() => State switch
    {
        Connected => $"Connected to {Host}",
        Waiting => $"Pending approval on {Host}",
        NoServer => "Not connected to a server",
        Refused => $"{Host} is busy. Retrying in a few minutes",
        Removed => $"Removed from {Host}. Reconnecting",
        Rejected => $"{Host} did not let this computer in",
        Unreachable => $"Cannot reach {Host}",
        IdentityUnreadable => "Cannot read the stored client credentials",
        _ => "Starting",
    };

    /// <summary>never throws, the check-ins matter more than this file</summary>
    public Status Save()
    {
        Logbook.Fill(this);
        NetBlock.Fill(this);
        JsonFile.TryWrite(FilePath, this);
        return this;
    }

    /// <summary>null when there's none yet, or it can't be read</summary>
    public static Status? Read() => JsonFile.TryRead<Status>(FilePath);
}
