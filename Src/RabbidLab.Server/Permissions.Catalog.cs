namespace RabbidLab.Server;

// what the page shows for each permission
public static partial class Permissions
{
    public static readonly IReadOnlyList<Part> Parts =
    [
        new("overview", "Overview", "overview", [new(OverviewView, "View the overview", "The Overview page: Rabbid Lab status and what's new.")]),
        new("links", "Links", "link",
        [
            new(LinksView, "View links", "The Links page and the status of each site."),
            new(LinksEdit, "Manage links", "Add, edit and remove links, including links only some roles see."),
            new(LinksOwn, "Add links only you see", "Add links of your own. The server checks them too, so an address inside the network shows whether it answers."),
        ]),
        new("sensors", "Sensors", "activity",
        [
            new(SensorsView, "View sensors", "The Sensors page: what is monitored, what is down, and history."),
            new(SensorsEdit, "Manage sensors", "Add, edit, pause and delete sensors and sensor groups."),
            new(SensorsAlerts, "Manage alerts and email", "Alert rules, the mail server and email recipients."),
            new(AlertsBanner, "See alert banners", "Alerts sent to the console banner show across every page until one of these people acknowledges them."),
        ]),
        new("seats", "Devices", "monitor",
        [
            new(SeatsView, "View computers", "Every computer with the client, its online status, the signed-in user, and its fields that are not secret."),
            new(SeatsWmi, "Query computers with WMI", "Read any WMI data on a computer: hardware, settings, services and security status. Read-only. Each query is recorded in the activity log."),
            new(SeatsNew, "View new computers", "See the computers that are pending approval, and the ones that were rejected."),
            new(SeatsApprove, "Approve new computers", "Approve computers that are pending approval.", [SeatsNew]),
            new(SeatsReject, "Reject new computers", "Reject a computer that is pending approval, and allow it again. It stays listed as rejected and its client stops asking.", [SeatsNew]),
            new(SeatsDecommission, "Decommission computers", "Take a computer out of use: its client is uninstalled, and it is kept under Decommissioned with its history until it is recommissioned or removed."),
            new(SeatsRemove, "Remove computers", "Remove a computer and everything kept about it from Devices. Its client must be approved again."),
            new(SeatsAdd, "Add computers", "Access the client installer, the Connect link and the Group Policy template."),
            new(SeatsSettings, "Change client settings", "Whether new computers require approval, and the groups computers are in: make, rename and delete them. What reaches the computers of a group is in its device policy, which a role has a level for."),
            new(SeatsFields, "Change fields on computers", "Type or change the value of a field on a computer, such as its asset tag or location."),
            new(SeatsFieldsSecret, "See secret fields", "Show the value of a secret field, such as a BIOS password. Each time is recorded in the activity log."),
            new(SeatsFieldsManage, "Manage fields", "Make, change and delete the fields themselves, in Settings, Devices."),
            new(SeatsGroups, "Change computer groups", "Move computers between groups. Someone moves a computer only between groups where their own roles have View, run and change."),
            new(SeatsActions, "Restart, wake and update computers", "Restart computers, wake them with Wake-on-LAN, and install missing Windows updates. Restarts and updates appear in Activity."),
            new(SeatsPrinters, "Manage print queues", "Pause, resume, restart and cancel print jobs on the print servers, and pause printing or cancel every job on a printer."),
            new(SeatsInstalls, "Install apps", "Install apps from the Installs page on computers for all users, as SYSTEM, and add apps by winget ID. Installs appear in Activity."),
            new(SeatsBlock, "Block network", "Cut a computer off from the network and the internet, and unblock it. A blocked computer stays connected to Rabbid Lab. Each block and unblock is recorded in the activity log."),
            new(SeatsRecovery, "Make and restore the recovery file", "Download a file that holds this server's identity and every computer's uninstall code, encrypted with a passphrase, and restore one into this server. Whoever has the file and its passphrase can stand in for this server to its computers."),
            new(SeatsWatch, "Change watched programs", "Add, change and delete the programs every client looks for, and choose whether a program is blocked. The list is under Devices, Watched programs."),
            new(ScriptsEdit, "Run typed scripts and add categories", "Run a script typed in on the spot, and add script categories. Which library scripts a role runs, views, edits and deletes is set under Scripts it runs. This permission can run any code on every computer."),
            new(Workflows, "Manage workflows", "Run jobs on computers by themselves when something happens to one, such as a new computer being approved."),
            new(Processes, "View and end processes", "The Tools tab of a computer: what is running on it now, and End on a process. Each process ended is recorded in the activity log."),
            new(Services, "Manage services", "The Tools tab of a computer: its services, and Start, Stop and Restart. Each change is recorded in the activity log."),
            new(Events, "View the event log", "The Tools tab of a computer: its Windows event logs (System, Application and Security), newest first, to filter and read."),
            new(Shell, "Use the command line", "The Tools tab of a computer: run PowerShell commands on it as SYSTEM, or as whoever is signed in to it, and see what they write. This permission can run any code on the computer. Each command is recorded in the activity log."),
            new(Files, "Browse and change files", "The Tools tab of a computer: its folders and files as SYSTEM, to download, upload, rename, delete and make folders. Every download, upload and change is recorded in the activity log."),
            new(Registry, "Change the registry", "The Tools tab of a computer: its registry as SYSTEM, to read, set, add, rename, export and delete keys and values. SAM and SECURITY are never opened. Each change is recorded in the activity log with the old value."),
            new(Drives, "View and look after drives", "The Tools tab of a computer: its drives, disks, BitLocker and mapped drives, and Free up space, Check for errors, Eject and Disconnect. Each runs as a job or is recorded in the activity log."),
            new(Screen, "Take screenshots", "The Tools tab of a computer: a picture of the screen of whoever is signed in. They see a note that IT took one, and each screenshot is recorded in the activity log."),
        ]),
        new("network", "Network", "globe",
        [
            new(NetworkView, "View the network", "The Network page: every device that answers on the ranges that are scanned, what it is and whether Rabbid Lab manages it."),
            new(NetworkScan, "Scan the network and edit devices", "Scan now, scan devices again, mark them as known, rename them, change their type and remove them from the list. With Manage jobs, make and change scan jobs."),
            new(NetworkSettings, "Change network scan settings", "The SNMP community devices are asked with, and Reset Network."),
        ]),
        new("sessions", "Sessions", "logout",
        [
            new(SessionsView, "View all sessions", "Everyone can always view their own sessions."),
            new(SessionsSignOut, "Sign out other users", "End another user's session immediately."),
        ]),
        new("updates", "Updates", "updates",
        [
            new(UpdatesView, "View updates", "The installed version, and the progress while an update installs."),
            new(UpdatesCheck, "Check for updates", "Check GitHub for updates now. For people who can install updates."),
            new(UpdatesInstall, "Install updates", "Rabbid Lab restarts while an update installs. This takes about a minute. Only people with this are told when an update is available, and see Updates in Settings."),
            new(UpdatesAuto, "Enable or disable automatic updates", "Whether new versions install automatically."),
        ]),
        new("console", "Console address", "browser", [new(ConsoleAddresses, "Manage console addresses", "Host names for the console, their DNS aliases and their certificates.")]),
        new("activity", "Activity", "activity", [new(ActivityView, "View activity", "Sign-ins, changes and updates, and who made them.")]),
        new("appearance", "Appearance", "brush", [new(AppearanceBrand, "Change the lab name, icon and accent colour", "Shown to everyone: the name in the top bar, its icon and the accent colour.")]),
        new("access", "Roles and people", "shield",
        [
            new(AccessView, "View roles and members", "Roles, their permissions and their members."),
            new(AccessMembers, "Manage role members", "Add groups, users and local accounts to roles below their own."),
            new(AccessRoles, "Manage roles", "Only roles below their own highest role."),
            new(AccessLocal, "Manage local accounts", "Create Rabbid Lab local accounts, set their passwords and remove them."),
            new(AccessMfa, "Reset MFA", "Clear another user's authenticator app, for example after a lost phone. Only for users in roles below their own."),
            new(AccessUnlock, "Unlock sign-ins", "Unlock usernames that are locked out after too many incorrect passwords, in Settings > Sign-in."),
        ]),
        new("ad", "Active Directory", "users",
        [
            new(AdView, "View Active Directory", "Users, groups and computers in the role's scope, and group members."),
            new(AdCreate, "Create users, groups, computers and OUs", "New users with a password and groups, new groups, new computer accounts and new OUs."),
            new(AdPassword, "Reset passwords and unlock accounts", "Set a new password, require a password change at next sign-in, and unlock accounts."),
            new(AdEnable, "Enable and disable accounts", "Enable and disable users and computers."),
            new(AdGroups, "Change group membership", "Add and remove group members."),
            new(AdChange, "Edit properties and account options", "Details, account options and expiration, rename, move, and restore from the Recycle Bin."),
            new(AdDelete, "Delete users, groups and computers", "Permanently delete them from the domain."),
            new(AdConnect, "Set up the service account", "Create or remove the service account Rabbid Lab uses to make Active Directory changes."),
            new(AdReadOnly, "View in read-only mode", "Before the service account is set up, view Active Directory and Group Policy as read by this server, when read-only mode is enabled. Users who can set up the service account always can."),
            new(AdAttributes, "Edit attributes", "Change any attribute in the Attribute browser, as ADSI Edit does, within the service account's scope."),
            new(AdWorkflows, "Manage jobs and workflows for people", "Create, edit and delete them in Automation, and change what anyone scheduled. Running one takes the permission for each of its steps."),
        ]),
        new("gpo", "Group Policy", "policy",
        [
            new(GpoView, "View Group Policy", "All GPOs, their links, settings and security filtering, WMI filters, backups, and the results on each computer."),
            new(GpoLink, "Link GPOs", "Link and unlink GPOs, disable and enforce links, change link order, and block inheritance on an OU."),
            new(GpoChange, "Create and edit GPOs", "Create and copy GPOs, rename them, disable their settings, manage WMI filters and security filtering, back up and restore."),
            new(GpoDelete, "Delete GPOs", "Delete GPOs and their links from the domain. Each GPO is backed up first."),
        ]),
        new("cloud", "Microsoft cloud", "cloud",
        [
            new(CloudView, "View Microsoft cloud", "Entra ID, Exchange, Microsoft 365 and Azure: users, groups, devices, mailboxes, licences and virtual machines. Read-only."),
            new(CloudConnect, "Connect Microsoft cloud", "Connect a Microsoft 365 tenant with a Global Administrator sign-in, and disconnect it, which deletes Rabbid Lab's app registration there."),
        ]),
        new("apps", "Connected apps", "link",
        [
            new(AppsView, "View connected apps", "The apps Rabbid Lab is connected to, their accounts, groups and roles, and the access rules."),
            new(AppsManage, "Manage connected apps", "Connect and remove apps, match accounts, change access rules and apply their changes. This permission can give anyone a group or role in a connected app."),
        ]),
        new("bots", "Bots", "message",
        [
            new(BotsView, "View bots", "The Discord bots, the servers they work in, their members and channels, and what each bot did."),
            new(BotsManage, "Manage bots", "Add and remove bots, change what they do, write posts as a bot, and kick, time out or ban members.", [BotsView]),
        ]),
        new("jobs", "Jobs", "history",
        [
            new(JobsView, "View jobs", "Automation, Jobs: every job, what it does, where and when it runs, and how its runs went."),
            new(JobsManage, "Manage jobs", "Make, change, run, turn on and off, and delete jobs. A job can only do what the person saving it may do by hand, on the computers their roles reach.", [JobsView]),
        ]),
        new("templates", "Company templates", "save",
        [
            new(TemplatesManage, "Manage company templates", "Settings, Company templates: make, edit, export and delete them. An exported file holds every script, role and package in the template, whatever the person's own roles let them see."),
        ]),
        new("windows", "Windows accounts", "key",
        [
            new(WindowsView, "View Windows accounts", "Local accounts on this server and on computers in Devices."),
            new(WindowsCreate, "Create Windows accounts", "Create accounts on this server or a computer in Devices, including administrators."),
            new(WindowsChange, "Edit Windows accounts", "Set passwords, enable and disable accounts, and change group membership, such as Administrators."),
            new(WindowsDelete, "Delete Windows accounts", "Permanently delete accounts from that computer."),
        ]),
    ];

    // here and not in Permissions.cs, they have to come after Parts
    private static readonly IReadOnlyDictionary<string, Action> ByKey =
        Parts.SelectMany(part => part.Actions).ToDictionary(action => action.Key);

    public static readonly IReadOnlySet<string> All = ByKey.Keys.ToHashSet();
}
