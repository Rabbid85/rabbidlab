using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>something we check on a timer</summary>
public sealed class Sensor
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>one of SensorKinds.All</summary>
    public string Kind { get; set; } = "ping";

    /// <summary>host, page address for web, the name to look up for dns</summary>
    public string Target { get; set; } = "";
    public int? Port { get; set; }

    /// <summary>dns server to ask, null for our own</summary>
    public string? Server { get; set; }

    /// <summary>web: null takes any answer, ok wants 200 to 399, text wants that plus Text on the page</summary>
    public string? Expect { get; set; }
    public string? Text { get; set; }

    /// <summary>dns: what the name should resolve to</summary>
    public string? Address { get; set; }

    /// <summary>cert: null is 21</summary>
    public int? WarnDays { get; set; }

    /// <summary>id in SensorLogins</summary>
    public string? Login { get; set; }

    /// <summary>parts that count, null for all of them</summary>
    public List<string>? Watch { get; set; }

    /// <summary>parts of its device in each of the four columns, then the ones that are off. Null for the usual</summary>
    public List<List<string>>? Shows { get; set; }

    /// <summary>id of the sensor whose device this one belongs to. Its own id keeps it apart, null works it out</summary>
    public string? PartOf { get; set; }

    /// <summary>nas: truenas or synology</summary>
    public string? Product { get; set; }

    /// <summary>percent free, null is 10</summary>
    public int? WarnFree { get; set; }

    /// <summary>snmp: uptime, ups, iface or oid</summary>
    public string? Value { get; set; }
    public string? Oid { get; set; }
    public string? Interface { get; set; }

    /// <summary>id of the computer in Devices whose client does the check</summary>
    public string? Seat { get; set; }
    public string? Service { get; set; }
    public string? Drive { get; set; }

    /// <summary>certificate we send the password to when Windows doesn't trust it</summary>
    public string? Pin { get; set; }

    /// <summary>typed in for Check now, never saved here</summary>
    [JsonIgnore]
    public Login? Typed { get; set; }

    /// <summary>only on Developer tools sensors, they go away by themselves</summary>
    public DateTime? Expires { get; set; }

    /// <summary>Check now, so any certificate will do</summary>
    [JsonIgnore]
    public bool Trying { get; set; }
    public string? Group { get; set; }

    /// <summary>seconds between checks</summary>
    public int Every { get; set; } = 60;

    /// <summary>alert type id, or none</summary>
    public string Rule { get; set; } = "normal";

    /// <summary>made by a watched link on Links</summary>
    public bool Link { get; set; }

    /// <summary>only in files from before alert types</summary>
    public AlertRule? Custom { get; set; }

    /// <summary>only in files from before alert types</summary>
    public List<string>? Channels { get; set; }

    /// <summary>misses in a row before it's down, null is 2, or 1 when it's checked hourly</summary>
    public int? DownAfter { get; set; }

    /// <summary>web: also warn this many days before the certificate runs out</summary>
    public int? CertDays { get; set; }

    /// <summary>down when it answers, for things that should be off</summary>
    public bool Invert { get; set; }

    /// <summary>seconds to wait for an answer</summary>
    public int? Timeout { get; set; }
    public List<string>? Tags { get; set; }

    /// <summary>while that one is down, this one doesn't alert</summary>
    public string? DependsOn { get; set; }
    public bool Paused { get; set; }

    /// <summary>null stays paused until someone resumes it</summary>
    public DateTime? PausedUntil { get; set; }

    /// <summary>paused along with this one, so it resumes with it too</summary>
    public string? PausedWith { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }
}

/// <summary>when an alert goes out</summary>
public sealed class AlertRule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";

    /// <summary>minutes down before the alert, 0 right away, -1 never</summary>
    public int After { get; set; }

    /// <summary>minutes between reminders, 0 for none</summary>
    public int Again { get; set; }

    /// <summary>also when it's back up</summary>
    public bool Back { get; set; } = true;
}

public sealed class SensorsFile
{
    public List<Sensor> Sensors { get; set; } = [];
    public List<string> Groups { get; set; } = [];

    /// <summary>one alert for everything that goes down together</summary>
    public bool Gather { get; set; }
    public int GatherSecs { get; set; } = 60;

    /// <summary>every sensor has an alert type now, the rest here is from before that</summary>
    public bool Typed { get; set; }
    public List<AlertRule> Rules { get; set; } = [];
    public bool RulesOwned { get; set; }
    public string? Default { get; set; }
    public AlertRule? Start { get; set; }
}
