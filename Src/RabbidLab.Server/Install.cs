namespace RabbidLab.Server;

/// <summary>Windows going on one computer, a new one somebody approved or one that a job reimages</summary>
public sealed class Install
{
    public string Id { get; set; } = "";

    /// <summary>the name it gets</summary>
    public string Computer { get; set; } = "";
    public string Setup { get; set; } = "";
    public string SetupName { get; set; } = "";
    public string Image { get; set; } = "";

    /// <summary>its id in Devices, a new computer has none until its client connects</summary>
    public string? Client { get; set; }

    /// <summary>false when a job reimages it</summary>
    public bool New { get; set; }

    /// <summary>the job run that reimages it, or on a new computer the one with the setup's steps</summary>
    public string? Run { get; set; }

    public string? Serial { get; set; }
    public string? Model { get; set; }
    public string? Mac { get; set; }
    public string? Via { get; set; }
    public string? Address { get; set; }

    /// <summary>the one to erase, null for its only disk or the one the old Windows is on</summary>
    public int? Disk { get; set; }
    public long? DiskSize { get; set; }

    public string By { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime Heard { get; set; }
    public DateTime? Finished { get; set; }

    /// <summary>for downloading the boot image, there's nothing secret in that</summary>
    public string? Ticket { get; set; }

    /// <summary>who the imaging tool and then the new Windows say they are, empty once it failed</summary>
    public string TokenHash { get; set; } = "";
    public string State { get; set; } = Installs.Waiting;
    public int Percent { get; set; }
    public string? Problem { get; set; }
}

/// <summary>installs.json</summary>
public sealed class InstallsFile
{
    public List<Install> Installs { get; set; } = [];
}
