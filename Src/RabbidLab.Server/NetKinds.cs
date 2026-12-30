using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>works out what a device is from what it answered</summary>
public static class NetKinds
{
    /// <summary>every kind and what the page calls it</summary>
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["router"] = "Router",
        ["switch"] = "Switch",
        ["ap"] = "Access point",
        ["server"] = "Server",
        ["pc"] = "PC",
        ["printer"] = "Printer",
        ["camera"] = "Camera",
        ["phone"] = "Phone or tablet",
        ["nas"] = "NAS",
        ["iot"] = "Smart device",
        ["unknown"] = "Unknown",
    };

    // words in what it says over SNMP
    private static readonly string[] PrinterWords =
    [
        "printer", "laserjet", "jetdirect", "officejet", "brother", "epson",
        "canon", "kyocera", "xerox", "ricoh", "lexmark", "konica", "sharp mx",
    ];
    private static readonly string[] HypervisorWords = ["esxi", "vmware esx"];
    private static readonly string[] AccessPointWords = ["access point", "uap", "unifi ap", "aironet", "instant on ap", "wap"];
    private static readonly string[] SwitchWords =
    [
        "switch", "cisco ios", "edgeswitch", "unifi switch", "procurve", "aruba",
        "junos", "routeros", "netgear", "tp-link", "dell networking",
    ];

    // words in who made its network card
    private static readonly string[] CameraMakers =
        ["hikvision", "dahua", "reolink", "axis communications", "amcrest", "hanwha", "vivotek", "uniview"];
    private static readonly string[] NasMakers = ["synology", "qnap", "asustor", "western digital", "buffalo"];
    private static readonly string[] NetworkMakers =
    [
        "ubiquiti", "cisco", "aruba", "juniper", "mikrotik", "routerboard", "fortinet", "netgear",
        "tp-link", "d-link", "zyxel", "meraki", "ruckus", "extreme",
    ];
    private static readonly string[] SmartMakers =
    [
        "espressif", "tuya", "shelly", "sonos", "nest", "ring", "ecobee",
        "philips lighting", "signify", "amazon", "roku", "lifi labs", "wiz", "homewizard",
    ];
    private static readonly string[] PhoneMakers =
    [
        "apple", "samsung", "google", "xiaomi", "oneplus", "huawei",
        "motorola", "oppo", "vivo", "realme", "nothing technology",
    ];

    /// <summary>the kind and the reason the page gives for it</summary>
    public static (string Kind, string Why) Classify(NetFacts facts, string? vendor) =>
        FromServices(facts, vendor)
        ?? FromSnmp(facts)
        ?? FromWindows(facts)
        ?? FromNetworkGear(facts, vendor)
        ?? FromVendor(vendor)
        ?? ("unknown", "Nothing it answered says what it is.");

    private static (string Kind, string Why)? FromServices(NetFacts facts, string? vendor)
    {
        if (facts.IsGateway)
        {
            return ("router", "It is the default gateway.");
        }
        if (HasPort(facts, 9100, 631, 515))
        {
            return ("printer", "Printing ports 9100, 631 or 515 are open.");
        }
        if (HasWord(facts.SnmpDescr, PrinterWords))
        {
            return ("printer", "SNMP reports a printer.");
        }
        if (HasPort(facts, 554))
        {
            return ("camera", "The RTSP video port 554 is open.");
        }
        if (IsMaker(vendor, CameraMakers))
        {
            return ("camera", $"{vendor} makes cameras.");
        }
        if (HasWord(facts.SnmpDescr, HypervisorWords))
        {
            return ("server", "SNMP reports VMware ESXi.");
        }
        if (HasPort(facts, 902))
        {
            return ("server", "VMware ESXi answers on port 902.");
        }
        if (IsMaker(vendor, NasMakers))
        {
            return ("nas", $"{vendor} makes NAS devices.");
        }
        if (HasPort(facts, 5000, 5001) && HasPort(facts, 445))
        {
            return ("nas", "Ports 5000 and 445 are open, as on a NAS.");
        }
        return null;
    }

    private static (string Kind, string Why)? FromSnmp(NetFacts facts)
    {
        if (HasWord(facts.SnmpDescr, AccessPointWords))
        {
            return ("ap", "SNMP reports a wireless access point.");
        }
        if (HasWord(facts.SnmpDescr, SwitchWords))
        {
            return ("switch", "SNMP reports network gear.");
        }
        return null;
    }

    private static (string Kind, string Why)? FromWindows(NetFacts facts)
    {
        // Devices already knows what it runs
        if (HasWord(facts.Os, "server"))
        {
            return ("server", $"{facts.Os}.");
        }
        if (HasPort(facts, 88, 389, 53) && HasPort(facts, 445))
        {
            return ("server", "Domain controller ports 53, 88 and 389 are open.");
        }
        if (facts.Os is not null)
        {
            return ("pc", $"{facts.Os}.");
        }
        if (HasPort(facts, 135, 445, 3389))
        {
            return ("pc", "Windows ports 135, 445 or 3389 are open.");
        }
        if (facts.Ttl is > 64 and <= 128)
        {
            return ("pc", "It answers ping with TTL 128, as Windows does.");
        }
        return null;
    }

    private static (string Kind, string Why)? FromNetworkGear(NetFacts facts, string? vendor)
    {
        if (IsMaker(vendor, NetworkMakers))
        {
            return (IsMaker(vendor, "ruckus") ? "ap" : "switch", $"{vendor} makes network gear.");
        }
        if (facts.Ttl is > 128)
        {
            return ("switch", "It answers ping with TTL 255, as network gear does.");
        }
        return null;
    }

    private static (string Kind, string Why)? FromVendor(string? vendor)
    {
        if (IsMaker(vendor, SmartMakers))
        {
            return ("iot", $"{vendor} makes smart devices.");
        }
        if (vendor == MacVendors.Private)
        {
            return ("phone", "It uses a private Wi-Fi address, as phones and tablets do.");
        }
        if (IsMaker(vendor, PhoneMakers))
        {
            return ("phone", $"{vendor} makes phones and tablets, and no computer ports are open.");
        }
        if (IsMaker(vendor, "raspberry"))
        {
            return ("iot", "A Raspberry Pi.");
        }
        return null;
    }

    private static bool HasPort(NetFacts facts, params int[] ports) => ports.Any(facts.Ports.Contains);

    private static bool HasWord(string? text, params string[] words) =>
        text is not null && words.Any(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    // whole words, or every Engineering and Manufacturing would be a Ring
    private static bool IsMaker(string? vendor, params string[] makers) =>
        vendor is not null && makers.Any(maker => Regex.IsMatch(vendor, $@"\b{Regex.Escape(maker)}\b", RegexOptions.IgnoreCase));
}
