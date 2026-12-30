using System.Net;
using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>a sensor as the page sends it, see Sensor for what they mean</summary>
public sealed record SensorForm
{
    public string? Name { get; init; }
    public string? Kind { get; init; }
    public string? Target { get; init; }
    public int? Port { get; init; }
    public string? Server { get; init; }
    public string? Group { get; init; }
    public int? Every { get; init; }
    public string? Rule { get; init; }
    public string? Expect { get; init; }
    public string? Text { get; init; }
    public string? Address { get; init; }
    public int? WarnDays { get; init; }
    public string? Login { get; init; }
    public LoginForm? NewLogin { get; init; }
    public List<string>? Watch { get; init; }
    public string? Pin { get; init; }
    public string? Product { get; init; }
    public int? WarnFree { get; init; }
    public string? Value { get; init; }
    public string? Oid { get; init; }
    public string? Interface { get; init; }
    public string? Seat { get; init; }
    public string? Service { get; init; }
    public string? Drive { get; init; }
    public int? DownAfter { get; init; }
    public int? CertDays { get; init; }
    public bool? Invert { get; init; }
    public int? Timeout { get; init; }
    public List<string>? Tags { get; init; }
    public string? DependsOn { get; init; }
    public string? PartOf { get; init; }

    /// <summary>the form that would save this sensor as it is</summary>
    public static SensorForm Of(Sensor sensor) => new()
    {
        Name = sensor.Name,
        Kind = sensor.Kind,
        Target = sensor.Target,
        Port = sensor.Port,
        Server = sensor.Server,
        Group = sensor.Group,
        Every = sensor.Every,
        Rule = sensor.Rule,
        Expect = sensor.Expect,
        Text = sensor.Text,
        Address = sensor.Address,
        WarnDays = sensor.WarnDays,
        Login = sensor.Login,
        Watch = sensor.Watch,
        Pin = sensor.Pin,
        Product = sensor.Product,
        WarnFree = sensor.WarnFree,
        Value = sensor.Value,
        Oid = sensor.Oid,
        Interface = sensor.Interface,
        Seat = sensor.Seat,
        Service = sensor.Service,
        Drive = sensor.Drive,
        DownAfter = sensor.DownAfter,
        CertDays = sensor.CertDays,
        Invert = sensor.Invert,
        Timeout = sensor.Timeout,
        Tags = sensor.Tags,
        DependsOn = sensor.DependsOn,
    };
}

/// <summary>turns a form into a sensor we can check</summary>
public static partial class SensorForms
{
    public const int MostName = 60;
    private const int MostTags = 8;
    private static readonly int[] Intervals = [30, 60, 300, 3600];

    /// <summary>the sensor, or what's wrong with the form</summary>
    public static (Sensor? Sensor, string? Problem) Read(SensorForm form)
    {
        var sensor = new Sensor { Kind = SensorKinds.All.Contains(form.Kind) ? form.Kind! : "ping" };
        var problem = sensor.Kind switch
        {
            "web" => ReadPage(sensor, form),
            "port" or "cert" => ReadHost(sensor, form) ?? ReadPort(sensor, form),
            "dns" => ReadHost(sensor, form) ?? ReadLookup(sensor, form),
            "snmp" => ReadHost(sensor, form) ?? ReadSnmp(sensor, form),
            "svc" or "disk" => ReadClientCheck(sensor, form),
            _ => ReadHost(sensor, form),
        };
        problem ??= ReadName(sensor, form);
        if (problem is not null)
        {
            return (null, problem);
        }

        ReadOptions(sensor, form);
        return (sensor, null);
    }

    private static string? ReadHost(Sensor sensor, SensorForm form)
    {
        sensor.Target = form.Target?.Trim() ?? "";
        if (sensor.Target.Length is 0 or > 300)
        {
            return "Enter a host name or IP address, for example 192.168.2.23 or nas.example.com.";
        }
        return HostName().IsMatch(sensor.Target) ? null : "Enter a host name or IP address, without http:// or a path.";
    }

    private static string? ReadPage(Sensor sensor, SensorForm form)
    {
        var typed = form.Target?.Trim() ?? "";
        if (typed.Length is 0 or > 300)
        {
            return "Enter the page URL, for example https://192.168.2.23.";
        }

        var full = typed.Contains("://", StringComparison.Ordinal) ? typed : $"http://{typed}";
        var isUrl = Uri.TryCreate(full, UriKind.Absolute, out var page);
        if (!isUrl || page!.Scheme is not ("http" or "https") || page.Host.Length == 0)
        {
            return "The URL must start with http:// or https://.";
        }

        sensor.Target = page.ToString();
        sensor.Expect = form.Expect is "ok" or "text" ? form.Expect : null;
        if (page.Scheme == "https" && form.CertDays is 7 or 14 or 30)
        {
            sensor.CertDays = form.CertDays;
        }
        if (sensor.Expect != "text")
        {
            return null;
        }

        sensor.Text = form.Text?.Trim();
        return sensor.Text is { Length: > 0 and <= 200 }
            ? null
            : "Enter the text the page shows when it is working, up to 200 characters.";
    }

    private static string? ReadPort(Sensor sensor, SensorForm form)
    {
        sensor.Port = form.Port ?? (sensor.Kind == "cert" ? 443 : null);

        // 21 days is the default, so that one stays null
        if (sensor.Kind == "cert" && form.WarnDays is 14 or 30 or 60)
        {
            sensor.WarnDays = form.WarnDays;
        }
        return sensor.Port is >= 1 and <= 65535
            ? null
            : "Enter a port from 1 to 65535. For example, SMB is 445, LDAPS is 636 and Remote Desktop is 3389.";
    }

    private static string? ReadLookup(Sensor sensor, SensorForm form)
    {
        sensor.Server = Words.Blank(form.Server);
        if (sensor.Server is not null && !HostName().IsMatch(sensor.Server))
        {
            return "The DNS server must be a host name or IP address.";
        }

        sensor.Address = Words.Blank(form.Address);
        return sensor.Address is null || IPAddress.TryParse(sensor.Address, out _)
            ? null
            : "The expected address must be an IP address, for example 192.168.2.23. Leave it blank to accept any address.";
    }

    private static string? ReadSnmp(Sensor sensor, SensorForm form)
    {
        sensor.Value = Snmp.Values.Contains(form.Value) ? form.Value : "uptime";
        if (sensor.Value == "oid")
        {
            sensor.Oid = form.Oid?.Trim().TrimStart('.') ?? "";
            return OidPattern().IsMatch(sensor.Oid) ? null : "Enter the OID in dotted format, for example 1.3.6.1.2.1.1.3.0.";
        }
        if (sensor.Value == "iface")
        {
            sensor.Interface = form.Interface?.Trim();
            return sensor.Interface is { Length: > 0 and <= 100 }
                ? null
                : "Enter the interface name as it appears on the device, for example Port 5 or eth0.";
        }
        return null;
    }

    private static string? ReadClientCheck(Sensor sensor, SensorForm form)
    {
        if (Words.Blank(form.Seat) is not { } computer)
        {
            return "Select a computer.";
        }

        sensor.Seat = computer;
        sensor.Target = form.Target?.Trim() is { Length: > 0 and <= 100 } name ? name : computer;
        if (sensor.Kind == "svc")
        {
            sensor.Service = form.Service?.Trim();
            return sensor.Service is { Length: > 0 and <= 256 }
                ? null
                : "Enter the service name, for example Spooler or Print Spooler.";
        }

        var letter = (form.Drive ?? "").Trim().TrimEnd(':', '\\');
        if (letter.Length != 1 || !char.IsAsciiLetter(letter[0]))
        {
            return "Enter the drive letter, for example C.";
        }
        sensor.Drive = $"{letter.ToUpperInvariant()}:";
        return null;
    }

    private static string? ReadName(Sensor sensor, SensorForm form)
    {
        if (Words.Blank(form.Name) is { } typed)
        {
            sensor.Name = typed;
            return typed.Length <= MostName ? null : $"Names can be up to {MostName} characters.";
        }

        var name = sensor.Kind switch
        {
            "web" => new Uri(sensor.Target).Host,
            "svc" or "disk" => $"{sensor.Service ?? sensor.Drive} on {sensor.Target}",
            _ => sensor.Target,
        };
        sensor.Name = name.Length > MostName ? name[..MostName] : name;
        return null;
    }

    private static void ReadOptions(Sensor sensor, SensorForm form)
    {
        var isNetwork = sensor.Kind is "ping" or "port" or "web";
        sensor.Every = form.Every is { } every && Intervals.Contains(every) ? every : SensorKinds.DefaultEvery(sensor.Kind);
        sensor.Tags = CleanTags(form.Tags);
        sensor.Invert = isNetwork && form.Invert == true;
        if (form.DownAfter is 1 or 2 or 3 or 5)
        {
            sensor.DownAfter = form.DownAfter;
        }
        if ((isNetwork || sensor.Kind == "dns") && form.Timeout is 5 or 10 or 30)
        {
            sensor.Timeout = form.Timeout;
        }
        if (SensorKinds.HasCertificate(sensor.Kind))
        {
            sensor.Pin = Words.Blank(form.Pin);
        }
        if (sensor.Kind == "nas")
        {
            sensor.Product = form.Product == "synology" ? "synology" : "truenas";
        }

        // 10 % is the default, so that one stays null
        if (sensor.Kind is "nas" or "vmware" or "disk" && form.WarnFree is 5 or 20)
        {
            sensor.WarnFree = form.WarnFree;
        }

        var parts = SensorKinds.Parts(sensor.Kind);
        if (form.Watch is not null && !parts.All(form.Watch.Contains))
        {
            sensor.Watch = [.. parts.Where(form.Watch.Contains)];
        }
    }

    private static List<string>? CleanTags(List<string>? tags)
    {
        var clean = (tags ?? [])
            .OfType<string>()
            .Select(tag => tag.Trim().ToLowerInvariant())
            .Where(tag => tag.Length is > 0 and <= 24 && !tag.Any(char.IsControl))
            .Distinct()
            .Take(MostTags)
            .ToList();
        return clean.Count == 0 ? null : clean;
    }

    [GeneratedRegex(@"^\d+(\.\d+){2,127}$")]
    private static partial Regex OidPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._:-]{0,252}$")]
    private static partial Regex HostName();
}
