using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RabbidLab.Shared;

/// <summary>one of a computer's own accounts</summary>
[DataContract]
public sealed class WindowsAccount
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "fullName")]
    public string? FullName { get; set; }

    [DataMember(Name = "description")]
    public string? Description { get; set; }

    [DataMember(Name = "enabled")]
    public bool Enabled { get; set; }

    [DataMember(Name = "locked")]
    public bool Locked { get; set; }

    [DataMember(Name = "neverExpires")]
    public bool NeverExpires { get; set; }

    /// <summary>one Windows made itself, such as Guest</summary>
    [DataMember(Name = "builtIn")]
    public bool BuiltIn { get; set; }

    [DataMember(Name = "groups")]
    public List<string>? Groups { get; set; }

    /// <summary>ISO 8601 in UTC, the same as PasswordSet</summary>
    [DataMember(Name = "lastSignIn")]
    public string? LastSignIn { get; set; }

    [DataMember(Name = "passwordSet")]
    public string? PasswordSet { get; set; }
}

/// <summary>one of a computer's own groups</summary>
[DataContract]
public sealed class WindowsGroup
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "sid")]
    public string? Sid { get; set; }

    [DataMember(Name = "description")]
    public string? Description { get; set; }
}

/// <summary>who's in a computer's Administrators group</summary>
[DataContract]
public sealed class WindowsMember
{
    /// <summary>a list stops here</summary>
    public const int Max = 500;

    /// <summary>DOMAIN\name, or the SID of an account that was deleted</summary>
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "sid")]
    public string? Sid { get; set; }

    /// <summary>local, localgroup, user, group, computer, wellknown or unknown</summary>
    [DataMember(Name = "kind")]
    public string Kind { get; set; } = "unknown";
}
