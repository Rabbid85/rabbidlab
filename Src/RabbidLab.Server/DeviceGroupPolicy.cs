namespace RabbidLab.Server;

/// <summary>what Group Policy did on a computer</summary>
public sealed class DeviceGroupPolicy
{
    public DateTime? Checked { get; set; }
    public DeviceGpSide? Computer { get; set; }

    /// <summary>whoever is signed in</summary>
    public DeviceGpSide? User { get; set; }
    public List<DeviceGpError> Errors { get; set; } = [];
    public DeviceLocalPolicy? Local { get; set; }
}

/// <summary>the computer's or the user's half of it</summary>
public sealed class DeviceGpSide
{
    public string Who { get; set; } = "";

    /// <summary>the site, domain or OU it's in, Windows calls that a scope of management</summary>
    public string? Som { get; set; }
    public DateTime? Refreshed { get; set; }

    /// <summary>in seconds</summary>
    public double Took { get; set; }
    public bool Slow { get; set; }
    public string? Dc { get; set; }
    public List<DeviceGpo> Applied { get; set; } = [];
    public List<DeviceGpo> Denied { get; set; } = [];
}

public sealed class DeviceGpo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Link { get; set; }

    /// <summary>why it didn't apply, one of Inventories.GpoWhy</summary>
    public string? Why { get; set; }
}

public sealed class DeviceGpError
{
    public DateTime? When { get; set; }
    public string Source { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Warning { get; set; }
}

/// <summary>what's in force on the computer, wherever it was set</summary>
public sealed class DeviceLocalPolicy
{
    public int? MinLength { get; set; }
    public int? MaxAge { get; set; }
    public int? History { get; set; }
    public int? Lockout { get; set; }
    public int? LockoutMinutes { get; set; }
    public string? Firewall { get; set; }
    public string? Rdp { get; set; }
    public bool? Uac { get; set; }
    public bool? Smb1 { get; set; }
    public string? AuditLogon { get; set; }
}
