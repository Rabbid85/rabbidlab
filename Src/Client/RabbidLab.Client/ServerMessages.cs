using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

[DataContract]
internal sealed class JoinRequest
{
    [DataMember(Name = "computer")]
    public string Computer { get; set; } = "";

    [DataMember(Name = "os")]
    public string? Os { get; set; }

    [DataMember(Name = "version")]
    public string? Version { get; set; }

    /// <summary>from JoinProof, for the client on the server itself</summary>
    [DataMember(Name = "proof", EmitDefaultValue = false)]
    public string? Proof { get; set; }

    /// <summary>from InstallTicket, for a computer Rabbid Lab just installed</summary>
    [DataMember(Name = "ticket", EmitDefaultValue = false)]
    public string? Ticket { get; set; }
}

[DataContract]
internal sealed class JoinAnswer
{
    [DataMember(Name = "id")]
    public string Id { get; set; } = "";

    [DataMember(Name = "secret")]
    public string Secret { get; set; } = "";

    [DataMember(Name = "approved")]
    public bool Approved { get; set; }

    [DataMember(Name = "version")]
    public string? Version { get; set; }
}

[DataContract]
internal sealed class CheckInRequest
{
    [DataMember(Name = "computer")]
    public string Computer { get; set; } = "";

    [DataMember(Name = "os")]
    public string? Os { get; set; }

    [DataMember(Name = "version")]
    public string? Version { get; set; }

    [DataMember(Name = "user")]
    public string? User { get; set; }

    /// <summary>hash of the uninstall code this computer knows, so the server sees if its code works here</summary>
    [DataMember(Name = "code", EmitDefaultValue = false)]
    public string? Code { get; set; }

    /// <summary>when somebody last typed the uninstall code here, ISO 8601</summary>
    [DataMember(Name = "codeUsed", EmitDefaultValue = false)]
    public string? CodeUsed { get; set; }

    [DataMember(Name = "problems", EmitDefaultValue = false)]
    public List<ProblemReport>? Problems { get; set; }

    /// <summary>also in the inventory, but the disk alerts can't wait a day</summary>
    [DataMember(Name = "disks", EmitDefaultValue = false)]
    public List<DiskReport>? Disks { get; set; }

    /// <summary>if it's a domain controller</summary>
    [DataMember(Name = "dc")]
    public bool Dc { get; set; }

    [DataMember(Name = "laptop")]
    public bool Laptop { get; set; }

    /// <summary>the version this computer went back from</summary>
    [DataMember(Name = "failed", EmitDefaultValue = false)]
    public string? Failed { get; set; }

    /// <summary>if its network is blocked now</summary>
    [DataMember(Name = "blocked")]
    public bool Blocked { get; set; }

    [DataMember(Name = "blockedSince", EmitDefaultValue = false)]
    public string? BlockedSince { get; set; }

    [DataMember(Name = "blockedWhy", EmitDefaultValue = false)]
    public string? BlockedWhy { get; set; }

    /// <summary>how it was unblocked at the computer, since the last check-in</summary>
    [DataMember(Name = "opened", EmitDefaultValue = false)]
    public string? Opened { get; set; }

    [DataMember(Name = "openedAt", EmitDefaultValue = false)]
    public string? OpenedAt { get; set; }
}

/// <summary>older servers leave out what they don't know yet</summary>
[DataContract]
internal sealed class CheckInAnswer
{
    [DataMember(Name = "approved")]
    public bool Approved { get; set; }

    [DataMember(Name = "rejected")]
    public bool Rejected { get; set; }

    /// <summary>the client version the server has</summary>
    [DataMember(Name = "version")]
    public string? Version { get; set; }

    /// <summary>until when it may be uninstalled, ISO 8601. Null while it's locked</summary>
    [DataMember(Name = "removalUntil")]
    public string? RemovalUntil { get; set; }

    /// <summary>the server wants the client gone from this computer</summary>
    [DataMember(Name = "uninstall")]
    public bool Uninstall { get; set; }

    /// <summary>salt:hash of the uninstall code</summary>
    [DataMember(Name = "code")]
    public string? Code { get; set; }

    /// <summary>days without the server until the uninstall lock lets go, 0 for never</summary>
    [DataMember(Name = "unlockAfterDays")]
    public int? UnlockAfterDays { get; set; }

    [DataMember(Name = "identity")]
    public IdentityKey? Identity { get; set; }

    /// <summary>fingerprint of the key in the server's own certificate</summary>
    [DataMember(Name = "tls")]
    public string? Tls { get; set; }

    [DataMember(Name = "lab")]
    public LabLook? Lab { get; set; }

    [DataMember(Name = "help")]
    public HelpLook? Help { get; set; }

    /// <summary>the programs to watch for</summary>
    [DataMember(Name = "watch")]
    public WatchList? Watch { get; set; }

    /// <summary>if the server wants the network blocked</summary>
    [DataMember(Name = "block")]
    public bool? Block { get; set; }

    [DataMember(Name = "blockWhy")]
    public string? BlockWhy { get; set; }
}

/// <summary>the lab's own look</summary>
[DataContract]
internal sealed class LabLook
{
    [DataMember(Name = "name")]
    public string? Name { get; set; }

    /// <summary>what the client is called in Installed apps</summary>
    [DataMember(Name = "entry")]
    public string? Entry { get; set; }

    [DataMember(Name = "accent")]
    public string? Accent { get; set; }

    /// <summary>hash of its icon</summary>
    [DataMember(Name = "icon")]
    public string? Icon { get; set; }
}

[DataContract]
internal sealed class LabIcon
{
    /// <summary>PNG or SVG as a data URI, null when the lab has none</summary>
    [DataMember(Name = "icon")]
    public string? Icon { get; set; }
}

/// <summary>the settings of Ask IT for help</summary>
[DataContract]
internal sealed class HelpLook
{
    [DataMember(Name = "on")]
    public bool On { get; set; }

    [DataMember(Name = "text")]
    public string? Text { get; set; }

    /// <summary>all, ask (only when they tick it) or never</summary>
    [DataMember(Name = "pictures")]
    public string? Pictures { get; set; }
}

[DataContract]
internal sealed class HelpRequest
{
    [DataMember(Name = "title")]
    public string Title { get; set; } = "";

    [DataMember(Name = "detail")]
    public string? Detail { get; set; }

    [DataMember(Name = "user")]
    public string? User { get; set; }

    [DataMember(Name = "pictures")]
    public List<HelpPictureData> Pictures { get; set; } = new();

    [DataMember(Name = "facts")]
    public List<HelpFactData> Facts { get; set; } = new();
}

[DataContract]
internal sealed class HelpPictureData
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    /// <summary>PNG or JPEG as base64</summary>
    [DataMember(Name = "data")]
    public string Data { get; set; } = "";
}

[DataContract]
internal sealed class HelpFactData
{
    [DataMember(Name = "label")]
    public string Label { get; set; } = "";

    [DataMember(Name = "value")]
    public string Value { get; set; } = "";
}

/// <summary>the public half of the server's identity key, base64</summary>
[DataContract]
internal sealed class IdentityKey
{
    [DataMember(Name = "modulus")]
    public string Modulus { get; set; } = "";

    [DataMember(Name = "exponent")]
    public string Exponent { get; set; } = "";
}

[DataContract]
internal sealed class VouchRequest
{
    [DataMember(Name = "nonce")]
    public string Nonce { get; set; } = "";
}

[DataContract]
internal sealed class VouchAnswer
{
    [DataMember(Name = "modulus")]
    public string Modulus { get; set; } = "";

    [DataMember(Name = "exponent")]
    public string Exponent { get; set; } = "";

    [DataMember(Name = "tls")]
    public string Tls { get; set; } = "";

    [DataMember(Name = "sig")]
    public string Sig { get; set; } = "";
}

/// <summary>what the server says when it refuses something</summary>
[DataContract]
internal sealed class Said
{
    [DataMember(Name = "error")]
    public string? Error { get; set; }
}

[DataContract]
internal sealed class Nothing
{
}
