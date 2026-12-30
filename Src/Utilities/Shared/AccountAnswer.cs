using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RabbidLab.Shared;

/// <summary>how an order went, as JSON. Which of these are filled in depends on what was asked</summary>
[DataContract]
public sealed class AccountAnswer
{
    /// <summary>the State of a process that had ended already</summary>
    public const string Gone = "gone";

    [DataMember(Name = "id")]
    public string? Id { get; set; }

    [DataMember(Name = "ok")]
    public bool Ok { get; set; }

    [DataMember(Name = "error")]
    public string? Error { get; set; }

    /// <summary>it's done, except for this</summary>
    [DataMember(Name = "warning")]
    public string? Warning { get; set; }

    [DataMember(Name = "accounts")]
    public List<WindowsAccount>? Accounts { get; set; }

    [DataMember(Name = "groups")]
    public List<WindowsGroup>? Groups { get; set; }

    /// <summary>everybody in Administrators. Older clients don't send it</summary>
    [DataMember(Name = "admins", EmitDefaultValue = false)]
    public List<WindowsMember>? Admins { get; set; }

    [DataMember(Name = "state")]
    public string? State { get; set; }

    [DataMember(Name = "startType")]
    public string? StartType { get; set; }

    [DataMember(Name = "detail")]
    public string? Detail { get; set; }

    /// <summary>in bytes</summary>
    [DataMember(Name = "total")]
    public long? Total { get; set; }

    [DataMember(Name = "free")]
    public long? Free { get; set; }

    /// <summary>the exit code, when the command set one</summary>
    [DataMember(Name = "exit", EmitDefaultValue = false)]
    public int? Exit { get; set; }

    [DataMember(Name = "columns")]
    public List<string>? Columns { get; set; }

    /// <summary>text, number, date or yes for each column</summary>
    [DataMember(Name = "kinds")]
    public List<string>? Kinds { get; set; }

    [DataMember(Name = "rows")]
    public List<List<string>>? Rows { get; set; }

    /// <summary>there were more rows than these</summary>
    [DataMember(Name = "more")]
    public bool More { get; set; }

    [DataMember(Name = "spaces")]
    public List<string>? Spaces { get; set; }

    [DataMember(Name = "classes")]
    public List<string>? Classes { get; set; }

    public static AccountAnswer Failed(string? id, string error) => new() { Id = id, Ok = false, Error = error };
}
