using System;
using System.Runtime.Serialization;

namespace RabbidLab.Client;

/// <summary>one exact file or command somebody allowed in the console</summary>
[DataContract]
internal sealed class WatchAllowed
{
    [DataMember(Name = "path")] public string Path { get; set; } = "";
    [DataMember(Name = "hash", EmitDefaultValue = false)] public string? Hash { get; set; }
    [DataMember(Name = "command", EmitDefaultValue = false)] public string? Command { get; set; }

    // the server has the same check in WatchedProgram.cs. The hash is slow, so it's only read when it's needed
    public bool Covers(string? path, Func<string?> hash, string? command)
    {
        var isSamePath = string.Equals(Path, path, StringComparison.OrdinalIgnoreCase);
        if (Command is not null)
        {
            return isSamePath && Command == command?.Trim();
        }
        return Hash is null ? isSamePath : string.Equals(Hash, hash(), StringComparison.OrdinalIgnoreCase);
    }
}
