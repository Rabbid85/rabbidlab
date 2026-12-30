namespace RabbidLab.Server;

/// <summary>what a line is about, the category in the menu's own words</summary>
public sealed record ActivityKind(string Category, string Type);

/// <summary>which category and type a line of the Activity page has</summary>
public static class ActivityKinds
{
    private const string SignIns = "Sign-ins";
    private const string Directory = "Active Directory";
    private const string GroupPolicy = "Group Policy";
    private const string Devices = "Devices";
    private const string Imaging = "Imaging";
    private const string Sensors = "Sensors";
    private const string Links = "Links";
    private const string Alerts = "Alerts";
    private const string Jobs = "Jobs";
    private const string Workflows = "Workflows";
    private const string Scripts = "Scripts";
    private const string Settings = "Settings";

    // how the action starts, the longest one that fits counts. No category means the one of its area
    private static readonly (string Start, string? Category, string Type)[] ByAction =
    [
        ("note.", null, "Note"),
        ("signin", SignIns, "Sign-in"),
        ("signin.failed", SignIns, "Failed sign-in"),
        ("signin.refused", SignIns, "Failed sign-in"),
        ("signin.locked", SignIns, "Failed sign-in"),
        ("signin.flood", SignIns, "Failed sign-in"),
        ("signin.unlock", SignIns, "Unlock"),
        ("confirm.failed", SignIns, "Failed sign-in"),
        ("account.password.failed", SignIns, "Failed sign-in"),
        ("session.end", SignIns, "Sign-out"),
        ("signout", SignIns, "Sign-out"),
        ("mfa.", SignIns, "MFA"),
        ("account.", Settings, "Local account"),
        ("company.", Settings, "Company sign-in"),
        ("setup.local", Settings, "Setup"),
        ("setup.directory", Settings, "Setup"),
        ("role.", Settings, "Role"),
        ("dashboard.", "Overview", "Dashboard"),
        ("brand", Settings, "Appearance"),
        ("devtools", Settings, "Developer tools"),
        ("report.", Settings, "Report"),
        ("settings.", Settings, "Sign-in settings"),
        ("template.", Settings, "Company template"),
        ("update.", Settings, "Rabbid Lab update"),
        ("console.", Settings, "Console address"),
        ("recovery.", Settings, "Recovery file"),

        ("ad.", Directory, "Object"),
        ("ad.audit", Directory, "Settings"),
        ("ad.connect", Directory, "Connection"),
        ("ad.disconnect", Directory, "Connection"),
        ("ad.settings", Directory, "Settings"),
        ("ad.readonly", Directory, "Settings"),
        ("ad.recycle", Directory, "Settings"),
        ("ad.domain", Directory, "Domain"),
        ("ad.service", Directory, "Service account"),
        ("ad.computer", Directory, "Computer"),
        ("ad.group.", Directory, "Group"),
        ("ad.create", Directory, "User"),
        ("ad.delete", Directory, "User"),
        ("ad.disable", Directory, "User"),
        ("ad.enable", Directory, "User"),
        ("ad.expiry", Directory, "User"),
        ("ad.flag", Directory, "User"),
        ("ad.groups", Directory, "User"),
        ("ad.password", Directory, "User"),
        ("ad.unlock", Directory, "User"),
        ("ad.sync", "Sync", "Sync"),
        ("ad.job", Jobs, "Job"),
        ("ad.workflow", Workflows, "Workflow"),
        ("gpo.", GroupPolicy, "GPO"),
        ("gpo.gpmc", GroupPolicy, "Tools"),
        ("gpo.wmifilter", GroupPolicy, "WMI filter"),
        ("gpo.client", Devices, "Client"),
        ("windows.", Devices, "Local account"),

        ("client.", Devices, "Computer"),
        ("client.approve", Devices, "Approval"),
        ("client.allow", Devices, "Approval"),
        ("client.join", Devices, "Approval"),
        ("client.reject", Devices, "Approval"),
        ("client.block", Devices, "Network block"),
        ("client.unblock", Devices, "Network block"),
        ("client.code", Devices, "Client"),
        ("client.install", Devices, "Client"),
        ("client.left", Devices, "Client"),
        ("client.removal", Devices, "Client"),
        ("client.rollback", Devices, "Client"),
        ("client.settings", Devices, "Client"),
        ("client.stopped", Devices, "Client"),
        ("client.uninstall", Devices, "Client"),
        ("client.group", Devices, "Device group"),
        ("client.help", Devices, "Help request"),

        ("devices.wake", Devices, "Wake-up"),
        ("devices.wmi", Devices, "WMI query"),
        ("field.", Devices, "Field"),
        ("group.", Devices, "Device group"),
        ("policy.", Devices, "Device policy"),
        ("printers.", Devices, "Printer"),
        ("tools.", Devices, "Remote tool"),
        ("watch.", Devices, "Watched program"),
        ("app.", Devices, "Software"),
        ("swgroup.", Devices, "Software"),
        ("boot.", Imaging, "Boot media"),
        ("image.", Imaging, "Image"),
        ("imaging.", Imaging, "Reimage"),
        ("setup.", Imaging, "Setup"),
        ("job", Jobs, "Job"),
        ("workflow.", Workflows, "Workflow"),
        ("script.", Scripts, "Script"),

        ("link.", Links, "Link"),
        ("link.group", Links, "Link group"),
        ("sensor", Sensors, "Sensor"),
        ("alerts.", Alerts, "Alert rule"),
        ("alerts.ack", Alerts, "Alert"),
        ("banner.", Alerts, "Alert"),
        ("channel.", Alerts, "Notification"),
        ("network.", "Network", "Network device"),
        ("network.scan", "Network", "Network scan"),
    ];

    private static readonly (string Start, string? Category, string Type)[] LongestFirst =
        [.. ByAction.OrderByDescending(kind => kind.Start.Length)];

    // for an action that isn't in there
    private static readonly Dictionary<string, ActivityKind> ByArea = new()
    {
        ["sign-in"] = new(SignIns, "Sign-in"),
        ["access"] = new(Settings, "Roles and people"),
        ["users"] = new(Directory, "Object"),
        ["links"] = new(Links, "Link"),
        ["sensors"] = new(Sensors, "Sensor"),
        ["clients"] = new(Devices, "Computer"),
        ["bots"] = new("Bots", "Bot"),
        ["apps"] = new("Connected apps", "Connected app"),
        ["cloud"] = new("Microsoft cloud", "Connection"),
        ["network"] = new("Network", "Network device"),
    };

    private static readonly ActivityKind Other = new(Settings, "Settings");

    private static readonly Dictionary<string, string> ObjectTypes = new()
    {
        ["user"] = "User",
        ["group"] = "Group",
        ["computer"] = "Computer",
        ["ou"] = "Organizational unit",
        ["domain"] = "Domain",
    };

    public static ActivityKind Of(string area, string action)
    {
        var byArea = ByArea.GetValueOrDefault(area, Other);
        var known = Array.Find(LongestFirst, kind => action.StartsWith(kind.Start, StringComparison.Ordinal));
        return known.Start is null ? byArea : new ActivityKind(known.Category ?? byArea.Category, known.Type);
    }

    /// <summary>a change in AD says itself what kind of object it was made to</summary>
    public static ActivityKind Of(ActivityEntry entry, ChangeBrief? change)
    {
        var kind = Of(entry.Area, entry.Action);
        if (kind.Category != Directory || change is null)
        {
            return kind;
        }

        return kind with { Type = ObjectTypes.GetValueOrDefault(change.Kind, kind.Type) };
    }

    /// <summary>for what a computer did by itself</summary>
    public static ActivityKind OfComputer(string title) => title switch
    {
        DeviceActivity.ClientUpdated => new(Devices, "Client"),
        DeviceActivity.SoftwareChanged or DeviceActivity.InventoryReceived => new(Devices, "Software"),
        DeviceActivity.SignedIn => new(SignIns, "Windows sign-in"),
        DeviceActivity.SignedOut => new(SignIns, "Windows sign-out"),
        _ => new(Devices, "Connection"),
    };

    public static readonly ActivityKind OfSensor = new(Sensors, "Sensor");
}
