using System.Runtime.Serialization;

namespace RabbidLab.Imaging;

/// <summary>what the server knows a waiting computer by</summary>
[DataContract]
internal sealed class Ticket
{
    [DataMember(Name = "id")]
    public string Id { get; set; } = "";

    [DataMember(Name = "secret")]
    public string Secret { get; set; } = "";
}

/// <summary>what a waiting computer hears: waiting, removed, or install with its token</summary>
[DataContract]
internal sealed class WaitingAnswer
{
    [DataMember(Name = "state")]
    public string State { get; set; } = "";

    [DataMember(Name = "token")]
    public string? Token { get; set; }
}

/// <summary>how an install goes</summary>
[DataContract]
internal sealed class InstallReport
{
    [DataMember(Name = "token")]
    public string Token { get; set; } = "";

    [DataMember(Name = "state", EmitDefaultValue = false)]
    public string? State { get; set; }

    [DataMember(Name = "percent", EmitDefaultValue = false)]
    public int? Percent { get; set; }

    [DataMember(Name = "why", EmitDefaultValue = false)]
    public string? Why { get; set; }
}

/// <summary>what to install, and on which disk</summary>
[DataContract]
internal sealed class InstallOrder
{
    [DataMember(Name = "computer")]
    public string Computer { get; set; } = "";

    [DataMember(Name = "setup")]
    public string Setup { get; set; } = "";

    [DataMember(Name = "image")]
    public string Image { get; set; } = "";

    [DataMember(Name = "size")]
    public long Size { get; set; }

    [DataMember(Name = "hash")]
    public string Hash { get; set; } = "";

    [DataMember(Name = "room")]
    public long Room { get; set; }

    [DataMember(Name = "disk")]
    public int? Disk { get; set; }

    [DataMember(Name = "diskSize")]
    public long? DiskSize { get; set; }
}

/// <summary>how a capture goes</summary>
[DataContract]
internal sealed class CaptureReport
{
    [DataMember(Name = "token")]
    public string Token { get; set; } = "";

    [DataMember(Name = "state", EmitDefaultValue = false)]
    public string? State { get; set; }

    [DataMember(Name = "percent", EmitDefaultValue = false)]
    public int? Percent { get; set; }

    [DataMember(Name = "size", EmitDefaultValue = false)]
    public long? Size { get; set; }

    [DataMember(Name = "hash", EmitDefaultValue = false)]
    public string? Hash { get; set; }

    [DataMember(Name = "why", EmitDefaultValue = false)]
    public string? Why { get; set; }
}

/// <summary>which image to capture, how much of it the server has, and how large a piece may be</summary>
[DataContract]
internal sealed class CaptureOrder
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "at")]
    public long At { get; set; }

    [DataMember(Name = "piece")]
    public int Piece { get; set; }
}
