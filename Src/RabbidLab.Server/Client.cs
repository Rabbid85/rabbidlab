namespace RabbidLab.Server;

/// <summary>a computer with our client on it, saved in clients.json</summary>
public sealed class Client
{
    public string Id { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? Os { get; set; }
    public string? Version { get; set; }

    /// <summary>DOMAIN\name, null when nobody is signed in</summary>
    public string? User { get; set; }
    public string? Address { get; set; }
    public DateTime Joined { get; set; }
    public DateTime LastSeen { get; set; }

    /// <summary>null while it waits for approval</summary>
    public DateTime? Approved { get; set; }
    public string? ApprovedBy { get; set; }

    /// <summary>joined, but never checked in</summary>
    public bool Fresh { get; set; }

    /// <summary>SHA-256, only the client has the real secret</summary>
    public string SecretHash { get; set; } = "";

    /// <summary>uninstalling is allowed until then, otherwise it's locked</summary>
    public DateTime? RemovalUntil { get; set; }

    /// <summary>uninstall at the next check-in</summary>
    public bool Uninstall { get; set; }

    /// <summary>the uninstall code, encrypted. Works on the computer without us</summary>
    public string? Code { get; set; }

    /// <summary>what the computer checks the code against</summary>
    public string? CodeCheck { get; set; }

    /// <summary>the computer said it has the check</summary>
    public bool CodeHeld { get; set; }

    /// <summary>last time the code was typed there, so it's logged once</summary>
    public DateTime? CodeUsed { get; set; }

    /// <summary>its service said it was stopping, null again once it checks in</summary>
    public DateTime? Stopped { get; set; }

    /// <summary>newest first</summary>
    public List<ClientProblem>? Problems { get; set; }

    /// <summary>the client version that didn't work on it</summary>
    public string? WentBack { get; set; }

    /// <summary>only when someone picked the group, null means it gets one by itself</summary>
    public string? Group { get; set; }
    public string? GroupBy { get; set; }
    public DateTime? GroupAt { get; set; }
    public string? GroupWhy { get; set; }

    // files from before groups had tiers
    public int? Tier { get; set; }
    public string? TierBy { get; set; }
    public DateTime? TierAt { get; set; }
    public string? TierWhy { get; set; }

    /// <summary>network blocked since then, null when it isn't</summary>
    public DateTime? Blocked { get; set; }
    public string? BlockedBy { get; set; }
    public string? BlockedWhy { get; set; }

    /// <summary>the computer said the block is really in place</summary>
    public bool BlockSeen { get; set; }

    /// <summary>unblock asked while it was offline</summary>
    public DateTime? UnblockAsked { get; set; }

    /// <summary>last unblock, so an old block it still reports isn't taken for a new one</summary>
    public DateTime? Unblocked { get; set; }

    /// <summary>domain controller</summary>
    public bool Dc { get; set; }
    public bool Laptop { get; set; }

    /// <summary>stays listed, or it could just ask again</summary>
    public DateTime? Rejected { get; set; }
    public string? RejectedBy { get; set; }

    public DateTime? Decommissioned { get; set; }
    public string? DecommissionedBy { get; set; }

    /// <summary>when a decommissioned one was told to uninstall</summary>
    public DateTime? Left { get; set; }
}

/// <summary>an error the client ran into, the same one again only counts up</summary>
public sealed class ClientProblem
{
    /// <summary>update, windows-update, inventory, connection, orders or client</summary>
    public string Area { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime First { get; set; }
    public DateTime At { get; set; }
    public int Count { get; set; }
}

public sealed record ProblemForm(string? Area, string? Message, string? At, int Count);

public sealed class ClientsFile
{
    public List<Client> Clients { get; set; } = [];

    /// <summary>decommissioned ones, with their history</summary>
    public List<Client> Gone { get; set; } = [];

    /// <summary>new computers wait for approval</summary>
    public bool Approve { get; set; } = true;

    /// <summary>longest uninstall lock of any policy, 0 is forever. The installer reads it when this server is removed</summary>
    public int UnlockAfterDays { get; set; } = 30;
}

/// <summary>how a join went. Problem says why there's no client, Again means nothing about it is news</summary>
public sealed record JoinResult(Client? Client, string? Secret, string? Problem = null, bool Again = false);

/// <summary>what's new at a check-in. OldName is set when the computer was renamed</summary>
public sealed record CheckInResult(Client Client, bool CodeUsed, string? OldName, bool NameTaken);
