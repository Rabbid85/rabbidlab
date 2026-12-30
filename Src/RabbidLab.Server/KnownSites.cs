using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>homelab products we recognise by a site's name, host or page, with a description for each</summary>
public static class KnownSites
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(250);

    private sealed record Site(string Description, Regex Name, Regex Page);

    private static Site Known(string description, string name, string? page = null) =>
        new(description, new Regex(name, Options, Limit), new Regex(page ?? name, Options, Limit));

    // the first match wins. Dashboards name other products on their page, so they go first
    private static readonly Site[] Sites =
    [
        Known("Homarr dashboard", "homarr"),
        Known("Heimdall dashboard", "heimdall"),
        Known("Organizr dashboard", "organizr"),
        Known("Dashy dashboard", @"\bdashy\b"),
        Known("Dell iDRAC out-of-band management", "idrac", "idrac|integrated dell remote access"),
        Known("HPE iLO out-of-band management", @"\bilo\d?\b|integrated lights.out", @"integrated lights.out|hpe ilo\b"),
        Known("Supermicro IPMI out-of-band management", @"supermicro|\bipmi\b", "supermicro"),
        Known("VMware vCenter Server", @"vcenter|vsphere|\bvcsa\b", "vcenter|vsphere"),
        Known("VMware ESXi host", @"esxi|\besx\d*\b|vmware host client", @"esxi\b|esxuiapp"),
        Known("Proxmox Backup Server", @"proxmox backup|\bpbs\d*\b", "proxmox backup server"),
        Known("Proxmox VE host", @"proxmox|\bpve\d*\b", "proxmox"),
        Known("Xen Orchestra virtualization management", "xen orchestra|xcp-ng"),
        Known("Windows Admin Center", "windows admin center"),
        Known("TrueNAS storage", "truenas|freenas", @"truenas|freenas|<ix-root\b"),
        Known("Unraid server", "unraid"),
        Known("OpenMediaVault NAS", @"openmediavault|\bomv\d*\b", "openmediavault"),
        Known("Synology NAS", @"synology|diskstation|\bdsm\b", "synology"),
        Known("QNAP NAS", @"qnap|\bqu?ts\b", "qnap"),
        Known("UniFi network console", "unifi", @"\bunifi\b"),
        Known("TP-Link Omada controller", "omada"),
        Known("pfSense firewall", "pfsense"),
        Known("OPNsense firewall", "opnsense"),
        Known("FortiGate firewall", "fortigate|fortinet"),
        Known("MikroTik router", "mikrotik|routeros", "mikrotik|routeros|webfig"),
        Known("Ubiquiti EdgeRouter", "edgerouter|edgeos", "edgeos"),
        Known("Pi-hole DNS filtering", "pi-?hole", "pi-hole"),
        Known("AdGuard Home DNS filtering", "adguard"),
        Known("Technitium DNS server", "technitium"),
        Known("Home Assistant home automation", @"home ?assistant|\bhass\b", "home assistant|home-assistant"),
        Known("Node-RED automation", "node-red"),
        Known("Plex media server", @"\bplex\b"),
        Known("Jellyfin media server", "jellyfin"),
        Known("Emby media server", @"\bemby\b"),
        Known("Portainer container management", "portainer"),
        Known("Grafana dashboards", "grafana"),
        Known("Prometheus metrics", "prometheus"),
        Known("Zabbix monitoring", "zabbix"),
        Known("Uptime Kuma monitoring", "uptime[ -]?kuma"),
        Known("Nginx Proxy Manager reverse proxy", "nginx proxy manager"),
        Known("Traefik reverse proxy", "traefik"),
        Known("Nextcloud file sync and share", "nextcloud"),
        Known("Gitea Git server", "gitea"),
        Known("Forgejo Git server", "forgejo"),
        Known("GitLab", "gitlab"),
        Known("Vaultwarden password manager", "vaultwarden"),
        Known("Bitwarden password manager", "bitwarden"),
        Known("Cockpit server management", "cockpit"),
        Known("Webmin server management", "webmin"),
        Known("Veeam backup", "veeam"),
        Known("HP printer", "laserjet|officejet|deskjet", "laserjet|officejet|deskjet|hp embedded web server"),
    ];

    private static readonly HashSet<string> Ours = [.. Sites.Select(s => s.Description)];

    /// <summary>by name and host first, then by page. Only pass the page for sites on our own network, one on the internet names everything</summary>
    public static string? Describe(string? name, string? url, string? html = null)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var address) ? address.Host : url;
        var called = $"{name} {host}";
        if (Array.Find(Sites, s => Matches(s.Name, called)) is { } site)
        {
            return site.Description;
        }

        return string.IsNullOrEmpty(html) ? null : Array.Find(Sites, s => Matches(s.Page, html))?.Description;
    }

    /// <summary>one of the descriptions in here, so turning this off can take it away again</summary>
    public static bool IsOurs(string? description) => description is not null && Ours.Contains(description);

    private static bool Matches(Regex pattern, string text)
    {
        try
        {
            return pattern.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
