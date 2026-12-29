namespace RabbidLab.Server;

/// <summary>one of the built-in alerts, such as sensor.cert or seat.offline</summary>
public sealed class AlertSetting
{
    public bool On { get; set; } = true;

    /// <summary>minutes down before the first alert</summary>
    public int After { get; set; }

    /// <summary>minutes between reminders, 0 for none</summary>
    public int Again { get; set; }

    /// <summary>also say when it's over</summary>
    public bool Back { get; set; } = true;

    /// <summary>days left, percent free or failed sign-ins, whatever the alert counts</summary>
    public int Limit { get; set; }

    /// <summary>notification ids, the alert type's when it has one</summary>
    public List<string> To { get; set; } = [];
    public string? Type { get; set; }
}

public sealed class AlertsFile
{
    public Dictionary<string, AlertSetting> Rules { get; set; } = [];

    /// <summary>quiet hours, HH:mm on this server's clock</summary>
    public bool QuietOn { get; set; }
    public string QuietFrom { get; set; } = "22:00";
    public string QuietTo { get; set; } = "07:00";

    /// <summary>something going down still alerts during quiet hours</summary>
    public bool DownInQuiet { get; set; } = true;

    /// <summary>Seeded and Typed: files from old versions were brought over</summary>
    public bool Seeded { get; set; }
    public bool Typed { get; set; }

    /// <summary>the update we already told them about, and the failed one</summary>
    public Dictionary<string, string> Told { get; set; } = [];

    /// <summary>computers we already said are offline</summary>
    public List<string> OfflineTold { get; set; } = [];
    public List<AlertType> Types { get; set; } = [];

    /// <summary>the type new sensors and links start with</summary>
    public string? StartType { get; set; }
}

/// <summary>Default, Critical and so on. Sensors and links pick one: how long to wait, reminders, and where it goes</summary>
public sealed class AlertType
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int After { get; set; } = 5;
    public int Again { get; set; }
    public bool Back { get; set; } = true;
    public List<string> To { get; set; } = [];
}

/// <summary>Outcome is sent, partial, failed or held</summary>
public sealed record AlertEntry(DateTime At, string Rule, string Title, List<string> To, string Outcome, string? Why = null);

public sealed class AlertHistoryFile
{
    public List<AlertEntry> Entries { get; set; } = [];
}

/// <summary>Start makes it the type new sensors and links start with</summary>
public sealed record AlertTypeForm(string? Name, int? After, int? Again, bool? Back, List<string>? To, bool? Start);

public sealed record AlertSettingForm(bool? On, int? After, int? Again, bool? Back, int? Limit, List<string>? To, string? Type = null);

public sealed record QuietForm(bool? On, string? From, string? To, bool? DownStillGoes);
