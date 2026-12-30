using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

/// <summary>what Group Policy did on this computer, as the server gets it</summary>
[DataContract]
internal sealed class GroupPolicyReport
{
    /// <summary>when this was read, ISO 8601</summary>
    [DataMember(Name = "checked")]
    public string Checked { get; set; } = "";

    [DataMember(Name = "computer", EmitDefaultValue = false)]
    public GpSideReport? Computer { get; set; }

    [DataMember(Name = "user", EmitDefaultValue = false)]
    public GpSideReport? User { get; set; }

    [DataMember(Name = "errors")]
    public List<GpErrorReport> Errors { get; set; } = new();

    [DataMember(Name = "local", EmitDefaultValue = false)]
    public LocalPolicyReport? Local { get; set; }
}

/// <summary>the results for the computer, or for a user</summary>
[DataContract]
internal sealed class GpSideReport
{
    /// <summary>CONTOSO\PC01$ for a computer, CONTOSO\jsmith for a user</summary>
    [DataMember(Name = "who")]
    public string Who { get; set; } = "";

    /// <summary>where it is in the domain, such as contoso.com/Office/Computers</summary>
    [DataMember(Name = "som", EmitDefaultValue = false)]
    public string? Som { get; set; }

    /// <summary>when Group Policy last finished, ISO 8601</summary>
    [DataMember(Name = "refreshed", EmitDefaultValue = false)]
    public string? Refreshed { get; set; }

    /// <summary>in seconds</summary>
    [DataMember(Name = "took", EmitDefaultValue = false)]
    public double Took { get; set; }

    [DataMember(Name = "slow")]
    public bool Slow { get; set; }

    [DataMember(Name = "dc", EmitDefaultValue = false)]
    public string? Dc { get; set; }

    [DataMember(Name = "applied")]
    public List<GpGpoReport> Applied { get; set; } = new();

    [DataMember(Name = "denied")]
    public List<GpGpoReport> Denied { get; set; } = new();
}

[DataContract]
internal sealed class GpGpoReport
{
    [DataMember(Name = "id")]
    public string Id { get; set; } = "";

    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    /// <summary>where it's linked, such as contoso.com/Office</summary>
    [DataMember(Name = "link", EmitDefaultValue = false)]
    public string? Link { get; set; }

    /// <summary>why it didn't apply: security, wmi, disabled, link or empty</summary>
    [DataMember(Name = "why", EmitDefaultValue = false)]
    public string? Why { get; set; }
}

[DataContract]
internal sealed class GpErrorReport
{
    [DataMember(Name = "when")]
    public string When { get; set; } = "";

    [DataMember(Name = "source")]
    public string Source { get; set; } = "";

    [DataMember(Name = "text")]
    public string Text { get; set; } = "";

    [DataMember(Name = "warning")]
    public bool Warning { get; set; }
}

/// <summary>the settings Windows goes by now, wherever they came from</summary>
[DataContract]
internal sealed class LocalPolicyReport
{
    [DataMember(Name = "minLength", EmitDefaultValue = false)]
    public int? MinLength { get; set; }

    /// <summary>in days, 0 for never</summary>
    [DataMember(Name = "maxAge", EmitDefaultValue = false)]
    public int? MaxAge { get; set; }

    [DataMember(Name = "history", EmitDefaultValue = false)]
    public int? History { get; set; }

    /// <summary>wrong passwords until it locks, 0 for never</summary>
    [DataMember(Name = "lockout", EmitDefaultValue = false)]
    public int? Lockout { get; set; }

    [DataMember(Name = "lockoutMinutes", EmitDefaultValue = false)]
    public int? LockoutMinutes { get; set; }

    /// <summary>On, Off, or which profiles are on</summary>
    [DataMember(Name = "firewall", EmitDefaultValue = false)]
    public string? Firewall { get; set; }

    /// <summary>Off, On or On (NLA required)</summary>
    [DataMember(Name = "rdp", EmitDefaultValue = false)]
    public string? Rdp { get; set; }

    [DataMember(Name = "uac", EmitDefaultValue = false)]
    public bool? Uac { get; set; }

    [DataMember(Name = "smb1", EmitDefaultValue = false)]
    public bool? Smb1 { get; set; }

    /// <summary>Success, Failure, Success and Failure, or No auditing</summary>
    [DataMember(Name = "auditLogon", EmitDefaultValue = false)]
    public string? AuditLogon { get; set; }
}
