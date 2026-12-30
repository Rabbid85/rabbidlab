using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>what the client found on its computer. Null means an older client that never sent it, or Windows couldn't say</summary>
public sealed class DeviceInventory
{
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? Serial { get; set; }
    public string? Processor { get; set; }

    /// <summary>in bytes</summary>
    public long Memory { get; set; }

    /// <summary>when Windows last started</summary>
    public DateTime? Started { get; set; }

    public bool RestartNeeded { get; set; }

    public List<DeviceDisk> Disks { get; set; } = [];
    public List<DeviceProgram> Software { get; set; } = [];
    public List<DeviceUpdate> Updates { get; set; } = [];

    /// <summary>says nothing as long as MissingChecked is null</summary>
    public List<DeviceUpdate> Missing { get; set; } = [];
    public DateTime? MissingChecked { get; set; }

    /// <summary>the local Administrators group</summary>
    public List<WindowsMember>? Admins { get; set; }
    public List<WindowsAccount>? Locals { get; set; }
    public List<DevicePrinter>? Printers { get; set; }
    public List<string>? PrinterDrivers { get; set; }
    public DateTime? AdminsChecked { get; set; }

    /// <summary>kept while the computer is off, that's when Wake needs them</summary>
    public List<DeviceNic>? Nics { get; set; }

    /// <summary>newest first</summary>
    public List<DeviceHistory>? History { get; set; }

    /// <summary>on means most computers won't wake after Shut down</summary>
    public bool? FastStartup { get; set; }

    public DeviceGroupPolicy? GroupPolicy { get; set; }
    public DeviceHardening? Hardening { get; set; }
    public bool? Antivirus { get; set; }

    /// <summary>on the Windows drive</summary>
    public bool? BitLocker { get; set; }

    /// <summary>when this server got it</summary>
    public DateTime Received { get; set; }

    /// <summary>percent free on C, null when the computer didn't say</summary>
    public double? FreeOnC()
    {
        var disk = Disks.Find(disk => disk.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase));
        return disk is { Total: > 0 } ? 100.0 * disk.Free / disk.Total : null;
    }
}

/// <summary>sizes are in bytes</summary>
public sealed class DeviceDisk
{
    public string Name { get; set; } = "";
    public long Total { get; set; }
    public long Free { get; set; }
}

public sealed class DeviceProgram
{
    public string Name { get; set; } = "";
    public string? Version { get; set; }
    public string? Publisher { get; set; }

    /// <summary>the day, as Windows wrote it down</summary>
    public string? Installed { get; set; }
}

public sealed class DevicePrinter
{
    public string Name { get; set; } = "";
    public string? Driver { get; set; }
    public string? Port { get; set; }

    /// <summary>one of Inventories.PrinterKinds</summary>
    public string Kind { get; set; } = "local";
    public string? Address { get; set; }
    public bool Shared { get; set; }
    public bool Offline { get; set; }
    public string? Location { get; set; }
}

public sealed class DeviceNic
{
    public string Name { get; set; } = "";
    public string Mac { get; set; } = "";

    /// <summary>wired or wifi</summary>
    public string Kind { get; set; } = "wired";
    public string? Ip { get; set; }
    public int Prefix { get; set; }
    public bool Up { get; set; }

    /// <summary>Windows lets it wake the computer</summary>
    public bool? Wake { get; set; }

    /// <summary>the card's own switch for waking after a shutdown</summary>
    public bool? WakeOff { get; set; }
}

/// <summary>one line of Windows Update's history</summary>
public sealed class DeviceHistory
{
    public string Title { get; set; } = "";
    public string? Kb { get; set; }
    public DateTime? Date { get; set; }

    /// <summary>one of Inventories.HistoryResults</summary>
    public string Result { get; set; } = "installed";
}

/// <summary>installed or missing, a missing one has no day</summary>
public sealed class DeviceUpdate
{
    public string Kb { get; set; } = "";
    public string? Title { get; set; }
    public string? Kind { get; set; }
    public string? Installed { get; set; }

    /// <summary>antivirus definitions come several times a day, they don't count as missing</summary>
    public bool Definition { get; set; }
}

/// <summary>raw values from the computer's own registry and services, DcRules says what they mean</summary>
public sealed class DeviceHardening
{
    public DateTime? Checked { get; set; }
    public bool? SmbSigning { get; set; }
    public bool? Smb1 { get; set; }
    public int? LmLevel { get; set; }
    public bool? SpoolerRunning { get; set; }
    public int? SpoolerStart { get; set; }
    public int? Tls10 { get; set; }
    public int? Tls11 { get; set; }
    public int? Etypes { get; set; }
    public int? LapsDirectory { get; set; }
    public int? LapsDsrm { get; set; }
    public int? LapsLegacy { get; set; }
    public int? Multicast { get; set; }
    public int? LdapIntegrity { get; set; }
    public int? ChannelBinding { get; set; }
}
