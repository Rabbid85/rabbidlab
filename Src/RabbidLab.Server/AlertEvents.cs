namespace RabbidLab.Server;

/// <summary>one thing an alert can be made for</summary>
public sealed record AlertEvent(string Id, string Area, string Name, string Severity)
{
    /// <summary>settings of its own, like how full the disk is</summary>
    public string[] Fixed { get; init; } = [];

    /// <summary>what conditions can test</summary>
    public string[] Fields { get; init; } = [];

    /// <summary>how it reads under Alert me on a user. Null when it isn't about a user</summary>
    public string? User { get; init; }

    /// <summary>why you can't pick it yet</summary>
    public string? NotYet { get; init; }
    public string? Note { get; init; }

    /// <summary>counts another event, like spraying counts failed sign-ins</summary>
    public string? Of { get; init; }

    /// <summary>only when the fact has this flag</summary>
    public string? Flag { get; init; }
    public int Times { get; init; } = 1;
    public int Minutes { get; init; } = 10;
    public string Per { get; init; } = "account";
    public string Distinct { get; init; } = "";
}

/// <summary>everything you can get an alert for, in the order the page lists it</summary>
public static class AlertEvents
{
    public static readonly int[] Afters = [5, 15, 30, 60];
    public static readonly int[] Percents = [80, 90, 95];
    public static readonly string[] Computers = ["", "servers", "workstations"];
    public static readonly string[] Severities = ["critical", "warning", "info"];
    public static readonly string[] Pers = ["account", "address", "computer", "group", "all"];
    public static readonly string[] Distincts = ["", "account", "address", "computer"];
    public static readonly string[] Ops = ["is", "isnot", "oneof", "noneof", "contains", "starts", "between"];

    public static readonly string[] Privileged =
    [
        "Domain Admins",
        "Enterprise Admins",
        "Schema Admins",
        "Administrators",
        "Account Operators",
        "Backup Operators",
    ];

    private const string Logs = "From the domain controllers' Security logs.";
    private const string Audit = "From the AD audit, so changes made with any tool count.";
    private const string Later = "Not built yet.";
    private static readonly string[] SignIn = ["account", "address", "computer", "reason", "hour", "day"];
    private static readonly string[] Change = ["object", "kind", "by", "hour", "day"];
    private static readonly string[] Device = ["computer", "hour", "day"];
    private static readonly string[] Lab = ["account", "hour", "day"];

    public static readonly AlertEvent[] All =
    [
        new("ad.signin.fail", "Domain sign-ins", "A domain sign-in fails", "warning")
        {
            Fields = SignIn,
            User = "Has failed sign-ins",
            Note = $"{Logs} Wrong passwords and unknown accounts, over Kerberos and NTLM.",
        },
        new("ad.spray", "Domain sign-ins", "Many accounts fail from one address", "critical")
        {
            Fields = SignIn,
            Note = $"{Logs} Password spraying: one address trying many accounts.",
            Of = "ad.signin.fail",
            Times = 10,
            Minutes = 10,
            Per = "address",
            Distinct = "account",
        },
        new("ad.lockout", "Domain sign-ins", "An account is locked out", "warning")
        {
            Fields = ["account", "computer", "hour", "day"],
            User = "Is locked out",
            Note = Logs,
        },
        new("ad.signin.disabled", "Domain sign-ins", "Someone signs in with a disabled or expired account", "warning")
        {
            Fields = SignIn,
            User = "Tries to sign in while disabled or expired",
            Note = Logs,
        },
        new("ad.signin.many", "Domain sign-ins", "One account signs in on many computers", "warning")
        {
            Fields = SignIn,
            User = "Signs in on many computers",
            Note = Logs,
            Of = "ad.signin",
            Times = 5,
            Minutes = 60,
            Distinct = "computer",
        },
        new("ad.signin.new", "Domain sign-ins", "Someone signs in on a computer they don't usually use", "warning")
        {
            Fields = SignIn,
            User = "Signs in on a computer they don't usually use",
            Note = $"{Logs} Uses what was learned of each account.",
            Of = "ad.signin",
            Flag = "new",
        },
        new("ad.signin.hours", "Domain sign-ins", "Someone signs in outside their usual hours", "info")
        {
            Fields = SignIn,
            User = "Signs in outside their usual hours",
            Note = $"{Logs} Uses what was learned of each account.",
            Of = "ad.signin",
            Flag = "hours",
        },

        new("ad.group.add", "Active Directory", "Someone is added to a group", "warning")
        {
            Fields = [.. Change, "group"],
            User = "Is added to a group",
            Note = Audit,
        },
        new("ad.group.remove", "Active Directory", "Someone is removed from a group", "info")
        {
            Fields = [.. Change, "group"],
            User = "Is removed from a group",
            Note = Audit,
        },
        new("ad.password", "Active Directory", "A password is reset in Rabbid Lab", "info")
        {
            Fields = ["object", "by", "hour", "day"],
            User = "Has the password reset in Rabbid Lab",
            Note = "Resets made in Rabbid Lab. Windows doesn't log a reset made anywhere else.",
        },
        new("ad.disable", "Active Directory", "An account is disabled or enabled", "info")
        {
            Fields = Change,
            User = "Is disabled or enabled",
            Note = Audit,
        },
        new("ad.delete", "Active Directory", "Something is deleted", "warning")
        {
            Fields = Change,
            User = "Is deleted",
            Note = Audit,
            Per = "all",
        },
        new("ad.create", "Active Directory", "A user, group or computer is created", "info")
        {
            Fields = Change,
            Note = Audit,
            Per = "all",
        },
        new("ad.gpo", "Active Directory", "A Group Policy object is changed in Rabbid Lab", "warning")
        {
            Fields = ["by", "hour", "day"],
            Note = "Changes made in Rabbid Lab.",
            Per = "all",
        },
        new("ad.outside", "Active Directory", "Active Directory is changed outside Rabbid Lab", "info")
        {
            Fields = Change,
            Note = "From the AD audit: changes by any account other than the service account.",
            Per = "all",
        },

        new("dev.offline", "Devices", "A computer stops checking in", "warning")
        {
            Fixed = ["computers", "after"],
            Fields = Device,
            Per = "computer",
        },
        new("dev.disk", "Devices", "A disk is nearly full", "warning")
        {
            Fixed = ["computers", "percent"],
            Fields = Device,
            Per = "computer",
        },
        new("dev.updates", "Devices", "A computer is missing updates", "info")
        {
            Fixed = ["computers"],
            Fields = Device,
            Per = "computer",
        },
        new("dev.admins", "Devices", "Local administrators change on a computer", "warning")
        {
            Fields = Device,
            NotYet = $"Needs the last list kept to compare with. {Later}",
        },
        new("dev.new", "Devices", "A new computer connects", "info")
        {
            Fields = Device,
            Per = "computer",
        },
        new("dev.rollback", "Devices", "A client update is rolled back", "critical")
        {
            Fields = Device,
            Note = "The new client did not check in with the server, so the computer went back to the client before it. "
                + "Also when several computers do not check in again after a client update.",
            Per = "computer",
        },
        new("dev.uninstall", "Devices", "The client is uninstalled or removed", "warning")
        {
            Fields = ["by", "hour", "day"],
            Per = "all",
        },
        new(Watching.Event, "Devices", "A watched program is seen", "critical")
        {
            Fixed = ["computers"],
            Fields = ["program", "seen", "computer", "account", "hour", "day"],
            Note = "From the client on each computer: a program on the watch list (Devices, Watched programs) starts, "
                + "is installed, or its file arrives. An alert that names a program takes the place of the one for any "
                + "program.",
            Per = "computer",
        },
        new(ClientSessions.Event, "Devices", "Someone signs in to or out of a computer", "info")
        {
            Fixed = ["computers"],
            Fields = ["account", "session", "computer", "hour", "day"],
            User = "Signs in to or out of a computer",
            Note = "From the client on each computer, as someone signs in or out at the screen or over Remote Desktop.",
            Per = "computer",
        },

        new("net.new", "Network", "A new device joins the network", "info")
        {
            Fields = ["computer", "address", "hour", "day"],
            Note = "From the network scan, after its first scan.",
            Per = "all",
        },

        new("lab.down", "Sensors and links", "A sensor or link goes down", "warning")
        {
            NotYet = "Set on each sensor and link, with its alert type.",
        },
        new("lab.cert", "Sensors and links", "A certificate is about to expire", "info")
        {
            NotYet = "Set in Settings, Alert rules.",
        },

        new("print.stuck", "Printers", "A print queue is stuck", "warning")
        {
            NotYet = Later,
        },
        new("print.toner", "Printers", "A printer is low on toner", "info")
        {
            NotYet = $"Needs toner levels read over SNMP. {Later}",
        },

        new("apps.hand", "Connected apps", "Someone gets a role by hand in an app", "warning")
        {
            Note = "A group or role an access rule gives, held by someone who is in none of the rule's Active Directory "
                + "groups. Found at each sync.",
            Per = "all",
        },
        new("apps.sync", "Connected apps", "A connected app stops syncing", "warning")
        {
            Note = "Each app is read every 15 minutes.",
            Per = "all",
        },

        new("signin.fail", "Rabbid Lab", "Sign-ins to Rabbid Lab fail", "warning")
        {
            Fields = Lab,
            User = "Has failed sign-ins to Rabbid Lab",
        },
        new("signin.lock", "Rabbid Lab", "An account is locked out of Rabbid Lab", "warning")
        {
            Fields = Lab,
            User = "Is locked out of Rabbid Lab",
        },
        new("rl.role", "Rabbid Lab", "A Rabbid Lab role or its members change", "critical")
        {
            Fields = ["by", "hour", "day"],
            Per = "all",
        },
        new("rl.settings", "Rabbid Lab", "Rabbid Lab settings are changed", "info")
        {
            Fields = ["by", "hour", "day"],
            Per = "all",
        },
        new("rl.action", "Rabbid Lab", "An action is run on a computer", "info")
        {
            Fields = ["account", "computer", "hour", "day"],
            User = "Runs an action on a computer",
            Note = "Someone restarts, locks, blocks or runs something on a computer from Rabbid Lab: jobs, scripts, the "
                + "command line, files, the registry, and blocking its network.",
        },
        new("rl.action.many", "Rabbid Lab", "Many commands from one person", "warning")
        {
            Fields = ["account", "computer", "hour", "day"],
            User = "Runs many actions on computers",
            Note = "One person runs actions on computers far faster than usual.",
            Of = "rl.action",
            Times = 20,
            Minutes = 10,
        },
        new("rl.update", "Rabbid Lab", "An update fails to install", "warning")
        {
            Per = "all",
        },
        new("rl.svc", "Rabbid Lab", "The service account stops working", "critical")
        {
            Note = "The server tests the Active Directory service account every 15 minutes.",
            Per = "all",
        },
        new("rl.flow", "Rabbid Lab", "A workflow or offboarding stage fails", "warning")
        {
            Fields = ["object", "hour", "day"],
            User = "Has a workflow or offboarding stage fail",
            Per = "all",
        },
        new("rl.job", "Rabbid Lab", "A job fails", "warning")
        {
            Fields = ["hour", "day"],
            Note = "A job in Automation, Jobs fails, after any tries again. Each job says whether its failures send this.",
            Per = "all",
        },
    ];

    public static AlertEvent? Get(string? id) => All.FirstOrDefault(e => e.Id == id);
}
