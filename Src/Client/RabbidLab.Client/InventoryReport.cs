using System.Collections.Generic;
using System.Runtime.Serialization;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>what this computer is and has. What Windows wouldn't say is left out, and the server keeps what it had</summary>
[DataContract]
internal sealed class InventoryReport
{
    [DataMember(Name = "manufacturer")]
    public string? Manufacturer { get; set; }

    [DataMember(Name = "model")]
    public string? Model { get; set; }

    [DataMember(Name = "serial")]
    public string? Serial { get; set; }

    [DataMember(Name = "processor")]
    public string? Processor { get; set; }

    [DataMember(Name = "memory")]
    public long Memory { get; set; }

    /// <summary>when Windows last started, ISO 8601</summary>
    [DataMember(Name = "started", EmitDefaultValue = false)]
    public string? Started { get; set; }

    [DataMember(Name = "restartNeeded")]
    public bool RestartNeeded { get; set; }

    [DataMember(Name = "disks")]
    public List<DiskReport> Disks { get; set; } = new();

    [DataMember(Name = "software")]
    public List<ProgramReport> Software { get; set; } = new();

    [DataMember(Name = "updates")]
    public List<UpdateReport> Updates { get; set; } = new();

    [DataMember(Name = "missing")]
    public List<UpdateReport> Missing { get; set; } = new();

    /// <summary>when Windows Update last said what's missing, ISO 8601</summary>
    [DataMember(Name = "missingChecked", EmitDefaultValue = false)]
    public string? MissingChecked { get; set; }

    [DataMember(Name = "admins", EmitDefaultValue = false)]
    public List<WindowsMember>? Admins { get; set; }

    /// <summary>the computer's own accounts, without their groups</summary>
    [DataMember(Name = "locals", EmitDefaultValue = false)]
    public List<WindowsAccount>? Locals { get; set; }

    [DataMember(Name = "printers", EmitDefaultValue = false)]
    public List<PrinterReport>? Printers { get; set; }

    [DataMember(Name = "printerDrivers", EmitDefaultValue = false)]
    public List<string>? PrinterDrivers { get; set; }

    [DataMember(Name = "nics", EmitDefaultValue = false)]
    public List<NicReport>? Nics { get; set; }

    [DataMember(Name = "history", EmitDefaultValue = false)]
    public List<HistoryReport>? History { get; set; }

    /// <summary>shutting down is really hibernating, and many network cards won't wake it from that</summary>
    [DataMember(Name = "fastStartup", EmitDefaultValue = false)]
    public bool? FastStartup { get; set; }

    [DataMember(Name = "groupPolicy", EmitDefaultValue = false)]
    public GroupPolicyReport? GroupPolicy { get; set; }

    [DataMember(Name = "hardening", EmitDefaultValue = false)]
    public HardeningReport? Hardening { get; set; }

    [DataMember(Name = "antivirus", EmitDefaultValue = false)]
    public bool? Antivirus { get; set; }

    /// <summary>on the drive Windows is on</summary>
    [DataMember(Name = "bitLocker", EmitDefaultValue = false)]
    public bool? BitLocker { get; set; }
}

[DataContract]
internal sealed class DiskReport
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "total")]
    public long Total { get; set; }

    [DataMember(Name = "free")]
    public long Free { get; set; }
}

[DataContract]
internal sealed class ProgramReport
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "version", EmitDefaultValue = false)]
    public string? Version { get; set; }

    [DataMember(Name = "publisher", EmitDefaultValue = false)]
    public string? Publisher { get; set; }

    [DataMember(Name = "installed", EmitDefaultValue = false)]
    public string? Installed { get; set; }
}

[DataContract]
internal sealed class UpdateReport
{
    [DataMember(Name = "kb")]
    public string Kb { get; set; } = "";

    [DataMember(Name = "title", EmitDefaultValue = false)]
    public string? Title { get; set; }

    [DataMember(Name = "kind", EmitDefaultValue = false)]
    public string? Kind { get; set; }

    [DataMember(Name = "installed", EmitDefaultValue = false)]
    public string? Installed { get; set; }

    /// <summary>antivirus definitions come several times a day, so they don't count as missing</summary>
    [DataMember(Name = "definition", EmitDefaultValue = false)]
    public bool Definition { get; set; }
}

/// <summary>something Windows Update installed, or tried to</summary>
[DataContract]
internal sealed class HistoryReport
{
    [DataMember(Name = "title")]
    public string Title { get; set; } = "";

    [DataMember(Name = "kb", EmitDefaultValue = false)]
    public string Kb { get; set; } = "";

    /// <summary>ISO 8601</summary>
    [DataMember(Name = "date")]
    public string Date { get; set; } = "";

    /// <summary>installed, failed, cancelled or pending</summary>
    [DataMember(Name = "result")]
    public string Result { get; set; } = "installed";
}

[DataContract]
internal sealed class PrinterReport
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "driver", EmitDefaultValue = false)]
    public string? Driver { get; set; }

    [DataMember(Name = "port", EmitDefaultValue = false)]
    public string? Port { get; set; }

    /// <summary>tcpip, lpr, ipp, wsd, share, universal, virtual or local</summary>
    [DataMember(Name = "kind")]
    public string Kind { get; set; } = "local";

    /// <summary>its IP address, name or IPP address</summary>
    [DataMember(Name = "address", EmitDefaultValue = false)]
    public string? Address { get; set; }

    [DataMember(Name = "shared")]
    public bool Shared { get; set; }

    [DataMember(Name = "offline")]
    public bool Offline { get; set; }

    [DataMember(Name = "location", EmitDefaultValue = false)]
    public string? Location { get; set; }
}

[DataContract]
internal sealed class NicReport
{
    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    /// <summary>as AA:BB:CC:DD:EE:FF</summary>
    [DataMember(Name = "mac")]
    public string Mac { get; set; } = "";

    /// <summary>wired or wifi</summary>
    [DataMember(Name = "kind")]
    public string Kind { get; set; } = "wired";

    [DataMember(Name = "ip", EmitDefaultValue = false)]
    public string? Ip { get; set; }

    [DataMember(Name = "prefix", EmitDefaultValue = false)]
    public int Prefix { get; set; }

    [DataMember(Name = "up")]
    public bool Up { get; set; }

    /// <summary>if Windows lets it wake the computer</summary>
    [DataMember(Name = "wake", EmitDefaultValue = false)]
    public bool? Wake { get; set; }

    /// <summary>if the card's own setting for waking from shutdown is on</summary>
    [DataMember(Name = "wakeOff", EmitDefaultValue = false)]
    public bool? WakeOff { get; set; }
}
