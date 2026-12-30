using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

/// <summary>one thing the client did here. Never the name of a script or an administrator</summary>
[DataContract]
internal sealed class Act
{
    /// <summary>check, monitor, download, code, shield, alert, clock, message or plug</summary>
    [DataMember(Name = "icon")]
    public string Icon { get; set; } = "check";

    /// <summary>ok, warn or bad</summary>
    [DataMember(Name = "tone")]
    public string Tone { get; set; } = "ok";

    [DataMember(Name = "title")]
    public string Title { get; set; } = "";

    [DataMember(Name = "detail")]
    public string Detail { get; set; } = "";

    [DataMember(Name = "at")]
    public DateTime At { get; set; }
}

/// <summary>what the client did lately and what the server said about the window. Status takes from it what the window shows</summary>
[DataContract]
internal sealed class Logbook
{
    private const int MostActs = 40;
    private const int MinutesInDay = 24 * 60;
    private static readonly DateTime Epoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly object Gate = new();
    private static Logbook? loaded;
    private static byte[] written = Array.Empty<byte>();
    private static DateTime? serviceStarted;

    [DataMember(Name = "acts")]
    public List<Act> Acts { get; set; } = new();

    /// <summary>minutes since 2000 that had a check-in, for the last day</summary>
    [DataMember(Name = "ok")]
    public List<int> Ok { get; set; } = new();

    [DataMember(Name = "state")]
    public string? State { get; set; }

    [DataMember(Name = "version")]
    public string? Version { get; set; }

    [DataMember(Name = "installed")]
    public DateTime? Installed { get; set; }

    [DataMember(Name = "updated")]
    public DateTime? Updated { get; set; }

    [DataMember(Name = "waitingSince")]
    public DateTime? WaitingSince { get; set; }

    [DataMember(Name = "lostSince")]
    public DateTime? LostSince { get; set; }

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

    /// <summary>of the icon in lab-icon.png, null when there is none</summary>
    [DataMember(Name = "iconHash")]
    public string? IconHash { get; set; }

    /// <summary>the lab's own icon, the tray reads it</summary>
    public static string IconFile => Folder.File("lab-icon.png");

    private static string FilePath => Folder.Kept("logbook.json");

    private static int Minute(DateTime utc) => (int) (utc - Epoch).TotalMinutes;

    private static void Change(Action<Logbook> change)
    {
        try
        {
            lock (Gate)
            {
                var logbook = Load();
                change(logbook);
                logbook.Write();
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is SerializationException)
        {
            // still in memory, the next change writes it
        }
    }

    private static Logbook Load()
    {
        if (loaded is not null)
        {
            return loaded;
        }

        // none yet, or a broken one: start over
        loaded = JsonFile.TryRead<Logbook>(FilePath) ?? new Logbook();
        loaded.Acts ??= new List<Act>();
        loaded.Ok ??= new List<int>();
        return loaded;
    }

    private void Write()
    {
        var dayAgo = Minute(DateTime.UtcNow) - MinutesInDay;
        Ok.RemoveAll(minute => minute < dayAgo);
        if (Acts.Count > MostActs)
        {
            Acts.RemoveRange(MostActs, Acts.Count - MostActs);
        }

        // most check-ins change nothing in it
        var json = JsonFile.Json(this);
        if (json.SequenceEqual(written))
        {
            return;
        }

        WholeFile.Write(FilePath, json);
        written = json;
    }

    private void Insert(string icon, string tone, string title, string detail)
    {
        var act = new Act
        {
            Icon = icon,
            Tone = tone,
            Title = title,
            Detail = detail,
            At = DateTime.UtcNow,
        };
        Acts.Insert(0, act);
    }

    public static void Add(string icon, string tone, string title, string detail)
    {
        Change(logbook => logbook.Insert(icon, tone, title, detail));
    }

    /// <summary>the service started. Another version than last time means it was installed, updated or rolled back</summary>
    public static void Started(string version)
    {
        Change(logbook => logbook.Start(version));
    }

    private void Start(string version)
    {
        serviceStarted = DateTime.UtcNow;

        // older clients didn't keep this, they were installed when their folder was made
        Installed ??= Version is null ? DateTime.UtcNow : Directory.GetCreationTimeUtc(Folder.Data);
        if (Version == version)
        {
            return;
        }

        if (Version is null)
        {
            Insert("download", "ok", "Installed the client", $"Version {version}.");
            Updated = null;
        }
        else
        {
            if (IsOlder(version, Version))
            {
                Insert("download", "bad", $"Rolled the client back to {version}", $"{Version} did not check in with the server.");
            }
            else
            {
                Insert("download", "ok", $"Updated the client to {version}", $"From {Version}, by itself.");
            }

            Updated = DateTime.UtcNow;
        }

        Version = version;
    }

    private static bool IsOlder(string version, string than) =>
        System.Version.TryParse(version, out var one) && System.Version.TryParse(than, out var other) && one < other;

    public static void CheckedIn()
    {
        Change(logbook =>
        {
            var minute = Minute(DateTime.UtcNow);
            if (logbook.Ok.LastOrDefault() != minute)
            {
                logbook.Ok.Add(minute);
            }
        });
    }

    /// <summary>a job from the server ran here, noted without what it was</summary>
    public static void Job(bool isDone, double seconds)
    {
        if (isDone)
        {
            Add("code", "ok", "Ran a job", $"Sent from Rabbid Lab. Finished {Took(seconds)}.");
        }
        else
        {
            Add("code", "warn", "A job didn't finish", "Sent from Rabbid Lab. It stopped with an error.");
        }
    }

    private static string Took(double seconds)
    {
        if (seconds < 1.5)
        {
            return "in a second";
        }

        return seconds < 90 ? $"in {Math.Round(seconds):0} seconds" : $"in {Math.Round(seconds / 60):0} minutes";
    }

    /// <summary>what the server said at the last check-in</summary>
    public static void From(LabLook? lab, HelpLook? help)
    {
        Change(logbook =>
        {
            logbook.Lab = lab;
            logbook.Help = help;
        });
    }

    public static void Hardware(string? maker, string? model, string? serial)
    {
        Change(logbook =>
        {
            logbook.Maker = maker;
            logbook.Model = model;
            logbook.Serial = serial;
        });
    }

    public static void IconSaved(string? hash)
    {
        Change(logbook => logbook.IconHash = hash);
    }

    public static bool HasIcon(string? hash)
    {
        lock (Gate)
        {
            return Load().IconHash == hash;
        }
    }

    /// <summary>notes when the state changed, and fills in the parts of the status the window shows</summary>
    public static void Fill(Status status)
    {
        Change(logbook =>
        {
            var isShown = status.State is Status.Waiting or Status.Connected or Status.Unreachable or Status.NoServer;
            if (isShown && logbook.State != status.State)
            {
                logbook.NoteChange(logbook.State, status.State);
                logbook.State = status.State;
            }

            status.WaitingSince = status.State == Status.Waiting ? logbook.WaitingSince : null;
            status.Lab = logbook.Lab;
            status.Help = logbook.Help;
            status.Maker = logbook.Maker;
            status.Model = logbook.Model;
            status.Serial = logbook.Serial;
            status.Installed = logbook.Installed;
            status.Updated = logbook.Updated;
            status.ServiceStarted = serviceStarted;
        });
    }

    private void NoteChange(string? before, string now)
    {
        var lab = Lab?.Name ?? "Rabbid Lab";
        if (now == Status.Waiting && before is null or Status.NoServer or Status.Removed or Status.Starting)
        {
            WaitingSince = DateTime.UtcNow;
            Insert("clock", "warn", $"Asked to join {lab}", "An admin needs to approve it.");
        }
        else if (now == Status.Connected && before == Status.Waiting)
        {
            Insert("check", "ok", "Approved", $"An admin let it into {lab}.");
        }
        else if (now == Status.Unreachable && before is Status.Connected or Status.Waiting)
        {
            LostSince = DateTime.UtcNow;
            Insert("alert", "bad", "Lost touch with the server", "Check that this computer is on the network and the server is running.");
        }
        else if (now == Status.Connected && before == Status.Unreachable)
        {
            var detail = LostSince is { } lost ? $"After {Gone(DateTime.UtcNow - lost)}." : "It checks in every minute again.";
            Insert("check", "ok", "Back in touch", detail);
        }
    }

    private static string Gone(TimeSpan time)
    {
        if (time.TotalMinutes < 90)
        {
            return $"{Math.Max(1, (int) time.TotalMinutes)} minutes";
        }

        return time.TotalHours < 48 ? $"{(int) time.TotalHours} hours" : $"{(int) time.TotalDays} days";
    }
}
