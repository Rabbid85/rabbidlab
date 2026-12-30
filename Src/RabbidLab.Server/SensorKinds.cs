namespace RabbidLab.Server;

/// <summary>what's different per kind of sensor</summary>
public static class SensorKinds
{
    public const int CertificateWarnDays = 21;
    public const int WarnFree = 10;

    public static readonly string[] All =
        ["ping", "port", "web", "dns", "cert", "hw", "nas", "vmware", "unifi", "snmp", "svc", "disk"];

    public static bool SignsIn(string? kind) => HasCertificate(kind) || kind == "snmp";

    /// <summary>signs in over https, so there's a certificate to pin</summary>
    public static bool HasCertificate(string? kind) => kind is "hw" or "nas" or "vmware" or "unifi";

    public static string[] Parts(string kind) => kind switch
    {
        "hw" => Redfish.Parts,
        "nas" => ["pools", "disks", "space", "memory"],
        "vmware" => VMware.Parts,
        "unifi" => UniFi.Parts,
        "snmp" => Snmp.Parts,
        _ => [],
    };

    /// <summary>reads a whole device, not just whether it answers</summary>
    public static bool ReadsDevice(string kind) => kind is "nas" or "vmware" or "unifi";

    /// <summary>which kinds of credentials it takes</summary>
    public static string[] Logins(Sensor sensor) => sensor.Kind switch
    {
        "snmp" => ["community", "snmpv3"],
        "nas" when sensor.Product != "synology" => ["key"],
        "unifi" => ["key"],
        _ => ["user"],
    };

    public static int DefaultEvery(string kind) => kind switch
    {
        "cert" => 3600,
        "hw" or "nas" or "vmware" or "unifi" or "disk" => 300,
        _ => 60,
    };

    /// <summary>seconds before we give up on an answer</summary>
    public static int TimeoutOf(Sensor sensor) => sensor.Timeout ?? sensor.Kind switch
    {
        "web" => 10,
        "snmp" => 15,
        "hw" or "nas" or "vmware" or "unifi" or "svc" or "disk" => 45,
        _ => 5,
    };

    /// <summary>https address of a device we sign in to</summary>
    public static string AddressOf(Sensor sensor)
    {
        // DSM is on 5001, not 443
        var isPlainSynology = sensor.Product == "synology" && !sensor.Target.Contains(':');
        return DeviceHttp.Root(isPlainSynology ? $"{sensor.Target}:5001" : sensor.Target);
    }

    /// <summary>such as Ping · 192.168.2.27</summary>
    public static string Describe(Sensor sensor) => sensor.Kind switch
    {
        "port" => $"Port {sensor.Port} · {sensor.Target}",
        "web" => $"Web page · {sensor.Target}",
        "dns" when sensor.Server is not null => $"DNS lookup · {sensor.Target} on {sensor.Server}",
        "dns" => $"DNS lookup · {sensor.Target}",
        "cert" when sensor.Port is not (null or 443) => $"Certificate · {sensor.Target}:{sensor.Port}",
        "cert" => $"Certificate · {sensor.Target}",
        "hw" => $"Server hardware · {sensor.Target}",
        "nas" => $"Storage · {sensor.Target}",
        "vmware" => $"VMware · {sensor.Target}",
        "unifi" => $"UniFi · {sensor.Target}",
        "snmp" => $"SNMP · {sensor.Target}",
        "svc" => $"Windows service · {sensor.Service} on {sensor.Target}",
        "disk" => $"Disk space · {sensor.Drive} on {sensor.Target}",
        _ => $"Ping · {sensor.Target}",
    };
}
