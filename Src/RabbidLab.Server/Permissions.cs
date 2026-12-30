namespace RabbidLab.Server;

/// <summary>every permission a role can have. Saved in roles.json, so a key never changes</summary>
public static partial class Permissions
{
    public const string OverviewView = "overview.view";
    public const string SeatsView = "seats.view";
    public const string SeatsWmi = "seats.wmi";
    public const string SeatsNew = "seats.new";
    public const string SeatsApprove = "seats.approve";
    public const string SeatsReject = "seats.reject";
    public const string SeatsDecommission = "seats.decommission";
    public const string SeatsRemove = "seats.remove";
    public const string SeatsFields = "seats.fields";
    public const string SeatsFieldsSecret = "seats.fields.secret";
    public const string SeatsFieldsManage = "seats.fields.manage";
    public const string SeatsAdd = "seats.add";
    public const string SeatsSettings = "seats.settings";
    public const string SeatsGroups = "seats.groups";
    public const string SeatsActions = "seats.actions";
    public const string SeatsInstalls = "seats.installs";
    public const string SeatsPrinters = "seats.printers";
    public const string SeatsWatch = "seats.watch";
    public const string SeatsBlock = "seats.block";
    public const string SeatsRecovery = "seats.recovery";

    // never given by hand, it comes from the script levels (ScriptAccess.RunsAny)
    public const string ScriptsRun = "seats.scripts.run";

    public const string ScriptsEdit = "seats.scripts.edit";
    public const string Workflows = "seats.workflows";
    public const string Processes = "seats.processes";
    public const string Services = "seats.services";
    public const string Shell = "seats.shell";
    public const string Events = "seats.events";
    public const string Files = "seats.files";
    public const string Registry = "seats.registry";
    public const string Drives = "seats.drives";
    public const string Screen = "seats.screen";
    public const string SessionsView = "sessions.view";
    public const string SessionsSignOut = "sessions.signout";
    public const string UpdatesView = "updates.view";
    public const string UpdatesCheck = "updates.check";
    public const string UpdatesInstall = "updates.install";
    public const string UpdatesAuto = "updates.auto";
    public const string AppearanceBrand = "appearance.brand";
    public const string ActivityView = "activity.view";
    public const string AccessView = "access.view";
    public const string AccessMembers = "access.members";
    public const string AccessRoles = "access.roles";
    public const string AccessLocal = "access.local";
    public const string AccessMfa = "access.mfa";
    public const string AccessUnlock = "access.unlock";
    public const string AdView = "ad.view";
    public const string AdCreate = "ad.create";
    public const string AdChange = "ad.change";
    public const string AdPassword = "ad.password";
    public const string AdEnable = "ad.enable";
    public const string AdGroups = "ad.groups";
    public const string AdDelete = "ad.delete";
    public const string AdConnect = "ad.connect";
    public const string AdAttributes = "ad.attributes";
    public const string AdWorkflows = "ad.workflows";
    public const string AdReadOnly = "ad.readonly";
    public const string GpoView = "gpo.view";
    public const string GpoLink = "gpo.link";
    public const string GpoChange = "gpo.change";
    public const string GpoDelete = "gpo.delete";
    public const string WindowsView = "windows.view";
    public const string WindowsCreate = "windows.create";
    public const string WindowsChange = "windows.change";
    public const string WindowsDelete = "windows.delete";
    public const string LinksView = "links.view";
    public const string LinksEdit = "links.edit";
    public const string LinksOwn = "links.own";
    public const string SensorsView = "sensors.view";
    public const string SensorsEdit = "sensors.edit";
    public const string SensorsAlerts = "sensors.alerts";
    public const string AlertsBanner = "alerts.banner";
    public const string ConsoleAddresses = "console.address";
    public const string NetworkView = "network.view";
    public const string NetworkScan = "network.scan";
    public const string NetworkSettings = "network.settings";
    public const string CloudView = "cloud.view";
    public const string CloudConnect = "cloud.connect";
    public const string AppsView = "apps.view";
    public const string AppsManage = "apps.manage";
    public const string BotsView = "bots.view";
    public const string BotsManage = "bots.manage";
    public const string JobsView = "jobs.view";
    public const string JobsManage = "jobs.manage";
    public const string TemplatesManage = "templates.manage";

    /// <summary>Needs are turned on along with it</summary>
    public sealed record Action(string Key, string Name, string About, IReadOnlyList<string>? Needs = null);

    /// <summary>one part of the product and what people can do there</summary>
    public sealed record Part(string Key, string Name, string Icon, IReadOnlyList<Action> Actions);

    /// <summary>the ones a scope limits to its OUs. The service account isn't one, it's for the whole domain</summary>
    public static readonly IReadOnlySet<string> Scoped = new HashSet<string>
    {
        AdView,
        AdCreate,
        AdPassword,
        AdEnable,
        AdGroups,
        AdChange,
        AdDelete,
        AdAttributes,
    };

    /// <summary>these were part of ad.change once</summary>
    public static readonly IReadOnlyList<string> WasChange = [AdPassword, AdEnable, AdGroups];

    public static readonly IReadOnlyList<string> Gpo = [GpoView, GpoLink, GpoChange, GpoDelete];

    /// <summary>what User starts with</summary>
    public static readonly IReadOnlyList<string> Basic = [OverviewView, LinksView, UpdatesView, UpdatesCheck];

    /// <summary>its name, or the key when it's gone</summary>
    public static string NameOf(string key) => ByKey.GetValueOrDefault(key)?.Name ?? key;

    /// <summary>with the ones they need, approving new computers is no use without seeing them</summary>
    public static IReadOnlyList<string> Complete(IReadOnlyList<string> permissions) =>
        [.. permissions.Union(permissions.SelectMany(key => ByKey.GetValueOrDefault(key)?.Needs ?? []))];

    /// <summary>the catalog with the product's own name in it</summary>
    public static IReadOnlyList<Part> Shown() => Product.Title == Product.Software ? Parts : [.. Parts.Select(WithTitle)];

    private static Part WithTitle(Part part) => part with { Actions = [.. part.Actions.Select(WithTitle)] };

    private static Action WithTitle(Action action) => action with { Name = WithTitle(action.Name), About = WithTitle(action.About) };

    private static string WithTitle(string text) => text.Replace(Product.Software, Product.Title);
}
