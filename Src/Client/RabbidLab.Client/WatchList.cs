using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

/// <summary>the programs the server looks for, the stamp changes when they do</summary>
[DataContract]
internal sealed class WatchList
{
    [DataMember(Name = "stamp")] public string Stamp { get; set; } = "";
    [DataMember(Name = "programs")] public List<WatchProgram> Programs { get; set; } = new();
}

[DataContract]
internal sealed class WatchProgram
{
    [DataMember(Name = "id")] public string Id { get; set; } = "";
    [DataMember(Name = "name")] public string Name { get; set; } = "";
    [DataMember(Name = "start")] public bool Start { get; set; }
    [DataMember(Name = "install")] public bool Install { get; set; }
    [DataMember(Name = "arrive")] public bool Arrive { get; set; }
    [DataMember(Name = "end")] public bool End { get; set; }

    /// <summary>blocks this computer's network when it starts</summary>
    [DataMember(Name = "block")] public bool Block { get; set; }
    [DataMember(Name = "matches")] public List<WatchWay> Matches { get; set; } = new();

    /// <summary>false alarms, left alone</summary>
    [DataMember(Name = "allow", EmitDefaultValue = false)] public List<WatchAllowed>? Allow { get; set; }

    public bool Allows(string? path, Func<string?> hash, string? command) =>
        Allow?.Any(one => one.Covers(path, hash, command)) == true;
}

/// <summary>one way to recognise a program</summary>
[DataContract]
internal sealed class WatchWay
{
    public const string FileName = "name";
    public const string InsideName = "inside";
    public const string Publisher = "publisher";
    public const string Text = "text";
    public const string Hash = "hash";
    public const string Command = "cmd";
    public const string Product = "product";

    [DataMember(Name = "by")] public string By { get; set; } = "";
    [DataMember(Name = "value")] public string Value { get; set; } = "";

    public bool IsOnFile => By is FileName or InsideName or Publisher or Text or Hash;
}

/// <summary>one time a program was seen</summary>
[DataContract]
internal sealed class SeenReport
{
    public const string Started = "started";
    public const string Running = "running";
    public const string Installed = "installed";
    public const string Arrived = "arrived";

    [DataMember(Name = "program")] public string Program { get; set; } = "";
    [DataMember(Name = "how")] public string How { get; set; } = "";
    [DataMember(Name = "path", EmitDefaultValue = false)] public string? Path { get; set; }
    [DataMember(Name = "user", EmitDefaultValue = false)] public string? User { get; set; }
    [DataMember(Name = "command", EmitDefaultValue = false)] public string? Command { get; set; }
    [DataMember(Name = "hash", EmitDefaultValue = false)] public string? Hash { get; set; }
    [DataMember(Name = "source", EmitDefaultValue = false)] public string? Source { get; set; }
    [DataMember(Name = "by")] public string By { get; set; } = "";
    [DataMember(Name = "value")] public string Value { get; set; } = "";
    [DataMember(Name = "ended")] public bool Ended { get; set; }
    [DataMember(Name = "endProblem", EmitDefaultValue = false)] public string? EndProblem { get; set; }
    [DataMember(Name = "blocked")] public bool Blocked { get; set; }
    [DataMember(Name = "at")] public string At { get; set; } = "";
    [DataMember(Name = "fileBlocked", EmitDefaultValue = false)] public bool FileBlocked { get; set; }
    [DataMember(Name = "pid", EmitDefaultValue = false)] public int ProcessId { get; set; }
    [DataMember(Name = "started", EmitDefaultValue = false)] public string? StartedAt { get; set; }
}
