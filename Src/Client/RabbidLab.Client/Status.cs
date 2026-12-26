using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>Result of the last round, written by the service to status.json for the tray. World-readable; holds nothing secret.</summary>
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

    /// <summary>Check-in interval by state: 5 minutes once approved (the open orders request keeps it online in between, Orders.cs), 1 minute while waiting for approval or unreachable, and once a day when the server rejected this computer, in case it is allowed after all. The window's ring counts the same.</summary>
    public static TimeSpan Every(string state) => state is Connected or Refused ? TimeSpan.FromMinutes(5) : state == Rejected ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(1);


    /// <summary>Why uninstall is allowed when the server didn't allow it: the uninstall code, or the offline limit.</summary>
    public const string ByCode = "code";
    public const string ByOffline = "offline";

    [DataMember(Name = "state")] public string State { get; set; } = Starting;
    [DataMember(Name = "server")] public string? Server { get; set; }
    [DataMember(Name = "computer")] public string Computer { get; set; } = Environment.MachineName;
    [DataMember(Name = "version")] public string Version { get; set; } = Agent.Version;
    /// <summary>The client version the server has, not the server's own.</summary>
    [DataMember(Name = "serverVersion")] public string? ServerVersion { get; set; }
    [DataMember(Name = "checkedIn")] public DateTime? CheckedIn { get; set; }
    [DataMember(Name = "problem")] public string? Problem { get; set; }

    /// <summary>Who is signed in to Windows, as the server is told.</summary>
    [DataMember(Name = "user")] public string? User { get; set; }

    /// <summary>Whether uninstalling is locked until the server allows it, and until when it's allowed when it is (Removal).</summary>
    [DataMember(Name = "locked")] public bool Locked { get; set; }
    [DataMember(Name = "removalUntil")] public DateTime? RemovalUntil { get; set; }
    [DataMember(Name = "unlocked")] public string? Unlocked { get; set; }

    // For the window (from Logbook.Fill): last check-in, join request, the lab's look, Ask IT for help, hardware, next round. Never what the client did.
    [DataMember(Name = "lastOk")] public DateTime? LastOk { get; set; }
    [DataMember(Name = "waitingSince")] public DateTime? WaitingSince { get; set; }
    [DataMember(Name = "lab")] public LabLook? Lab { get; set; }
    [DataMember(Name = "help")] public HelpLook? Help { get; set; }
    [DataMember(Name = "maker")] public string? Maker { get; set; }
    [DataMember(Name = "model")] public string? Model { get; set; }
    [DataMember(Name = "serial")] public string? Serial { get; set; }

    /// <summary>When the service checks in next, so the window's ring counts down to it.</summary>
    [DataMember(Name = "next")] public DateTime? Next { get; set; }

    // Window's Client card: this computer's id (never its secret), first install and last update dates, service start time.
    [DataMember(Name = "id")] public string? Id { get; set; }
    [DataMember(Name = "installed")] public DateTime? Installed { get; set; }
    [DataMember(Name = "updated")] public DateTime? Updated { get; set; }
    [DataMember(Name = "serviceStarted")] public DateTime? ServiceStarted { get; set; }

    // Network block (NetBlock): blocked or not, since when, and whether a local admin may unblock now (a day without the server).
    [DataMember(Name = "blocked")] public bool Blocked { get; set; }
    [DataMember(Name = "blockedSince")] public DateTime? BlockedSince { get; set; }
    [DataMember(Name = "adminUnblock")] public bool AdminUnblock { get; set; }

    private static string Path => Folder.File("status.json");

    /// <summary>A few words for the tray icon and the console.</summary>
    public string Describe() => State switch
    {
        Connected => $"Connected to {Host}",
        Waiting => $"Pending approval on {Host}",
        NoServer => "Not connected to a server",
        Refused => $"{Host} is busy. Retrying in a few minutes",
        Removed => $"Removed from {Host}. Reconnecting",
        Unreachable => $"Cannot reach {Host}",
        IdentityUnreadable => "Cannot read the stored client credentials",
        _ => "Starting",
    };

    public string Host => Uri.TryCreate(Server, UriKind.Absolute, out var u) ? u.Host : Server ?? "the server";

    public Status Save()
    {
        Logbook.Fill(this);
        NetBlock.Fill(this);
        var temp = Path + ".tmp";
        using (var file = File.Create(temp))
        {
            new DataContractJsonSerializer(typeof(Status)).WriteObject(file, this);
        }
        // The tray icon may be reading it this instant: a few tries, then the next round writes it.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(Path))
                {
                    File.Replace(temp, Path, null);
                }
                else
                {
                    File.Move(temp, Path);
                }
                return this;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(50);
            }
            catch (IOException)
            {
                return this;
            }
        }
    }

    public static Status? Read()
    {
        try
        {
            // Shared for writing and deleting, so the service can replace it while this reads.
            using var file = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return (Status?) new DataContractJsonSerializer(typeof(Status)).ReadObject(file);
        }
        catch (Exception e) when (e is IOException or SerializationException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
