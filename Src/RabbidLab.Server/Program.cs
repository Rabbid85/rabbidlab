using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Options;
using RabbidLab.Server;
using RabbidLab.Updater;

// Rabbid Lab: a homelab console in a browser. Runs as a Windows service (installed by Setup, Installer\) or in Docker, keeps everything in one data folder (DataFolder.cs), and updates itself from its GitHub releases (Updates.cs, Update.cs). Sign-in is local accounts or AD (SignIn.cs).

// --health: is Rabbid Lab answering? For Docker's HEALTHCHECK (the image has no curl): 0 if it is, 1 if not.
if (args.Contains("--health"))
{
    var url = (Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? $"http://+:{Product.DefaultPort}").Split(';')[0]
        .Replace("://+", "://127.0.0.1").Replace("://*", "://127.0.0.1").Replace("://0.0.0.0", "://127.0.0.1").Replace("://[::]", "://127.0.0.1");
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        using var answer = await http.GetAsync(url.TrimEnd('/') + "/api/health");
        return answer.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

// --open <address>: for the Start menu and desktop shortcuts. Checks Rabbid Lab answers, starts the service if not, opens the console.
if (args.Length >= 2 && args[0] == "--open")
{
    return await Opener.Open(args[1]);
}

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(options => options.ServiceName = Product.Name); // nothing changes outside a Windows service
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false); // answers don't name the web server
if (OperatingSystem.IsWindows() && Product.Dev)
{
    // Its own name in the Windows event log, so removing Rabbid Lab Dev leaves the release's alone.
#pragma warning disable CA1416 // only reached on Windows
    builder.Services.Configure<Microsoft.Extensions.Logging.EventLog.EventLogSettings>(settings => settings.SourceName = Product.Name);
#pragma warning restore CA1416
}

// Setup writes console.json next to the exe: the port (all NICs) and, for HTTPS, which certificate in the machine store. Without it Rabbid Lab listens where --urls or ASPNETCORE_URLS says, else HTTP on Product.DefaultPort.
builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "console.json"), optional: true, reloadOnChange: false);
if (string.IsNullOrEmpty(builder.Configuration["urls"]) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"))
    && !builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
{
    builder.WebHost.UseUrls($"http://+:{Product.DefaultPort}");
}

// Settings, activity log and encryption keys live in the data folder. On Windows the key ring is itself DPAPI-encrypted for the service account, so a copied folder is useless elsewhere.
builder.Services.AddSingleton(services => DataFolder.Resolve(services.GetRequiredService<IConfiguration>(), services.GetRequiredService<ILoggerFactory>().CreateLogger<DataFolder>()));
var keys = builder.Services.AddDataProtection().SetApplicationName(Product.Name);
if (OperatingSystem.IsWindows())
{
    keys.ProtectKeysWithDpapi();
}
builder.Services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(services => new ConfigureOptions<KeyManagementOptions>(options =>
    options.XmlRepository = new FileSystemXmlRepository(
        new DirectoryInfo(Path.Combine(services.GetRequiredService<DataFolder>().Path, "Keys")), services.GetRequiredService<ILoggerFactory>())));
builder.Services.AddSingleton<SettingsStore>();
builder.Services.AddProxies();
builder.Services.AddSingleton<ActivityLog>();
builder.Services.AddSingleton<ServerStatus>();
builder.Services.AddHttpClient();
// A background service that throws is logged and left stopped; the console keeps serving. Shutdown is capped at 10 seconds because an update waits for the service to stop.
builder.Services.Configure<HostOptions>(options =>
{
    options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
    options.ShutdownTimeout = TimeSpan.FromSeconds(10);
});

// Self-update: GitHub releases (Updates.cs) and the update engine (Src/Utilities/RabbidLab.Updater, Update.cs). A newer release is verified against the release signature and installed silently; Setup restarts the service.
builder.AddUpdates();
// Dev checks for a new build every minute while a page is open.
builder.Services.AddSingleton(new UpdateOptions { CheckWhileOpen = TimeSpan.FromMinutes(Product.Dev ? 1 : 5) });
builder.Services.AddSingleton<InstallerRunner>();
builder.Services.AddSingleton<IInstallerRunner, ConsoleInstallerRunner>(); // says what stopped an installer Windows wouldn't run
builder.Services.AddSingleton<IUpdateHost, ConsoleUpdateHost>();
builder.Services.AddSingleton<UpdateEngine>();
builder.Services.AddHostedService<UpdateWorker>();

// Port 443 too, if enabled (ConsoleAlso.cs). Decided first so the port 80 redirect knows where to send people.
var also = builder.PlanAlso(InstalledAlsoPort.WantedNow);
builder.Services.AddSingleton<IAlsoPort, InstalledAlsoPort>();

// Typing just the name: port 80 sends people on to Rabbid Lab's address (Redirect.cs), when Setup asked for it.
var redirect = builder.AddRedirectPort(also.Listening ? ConsoleAlso.Port : null);
builder.AddAlso(also); // after the redirect's, whose socket is handed to Kestrel the same way

// Signing in: a local account or Active Directory, set up on the first visit (SignIn.cs).
builder.Services.AddSignIn();
// Signing in with the company's Microsoft 365 or Google Workspace (CompanySignIn.cs).
builder.Services.AddSingleton(_ => new CompanyHttp());
builder.Services.AddSingleton<CompanySignIn>();

// the client on the computers, and what it is asked to do
builder.Services.AddSingleton<Clients>();
// Which computers get a new client, and when (ClientRollout.cs).
builder.Services.AddSingleton<ClientRollout>();
// The groups computers are in, and each role's level in them (DeviceGroups.cs).
builder.Services.AddSingleton<DeviceGroups>();
builder.Services.AddSingleton<BlockRequests>();
// The device policy each group uses, and each role's level for it (DevicePolicies.cs).
builder.Services.AddSingleton<DevicePolicies>();
builder.Services.AddSingleton<ServerIdentity>();
builder.Services.AddSingleton<IHereClient, HereClient>();

// Microsoft 365, Entra ID, Exchange and Azure through Rabbid Lab's app registration (MicrosoftCloud.cs, CloudApi.cs).
builder.Services.AddSingleton(_ => new CloudHttp());
builder.Services.AddSingleton<MicrosoftCloud>();
// Connected apps: their connectors, the access rules and the sync (ConnectedApps.cs).
builder.Services.AddConnectedApps();
// Bots: Discord bots that post, answer commands and look after members (Bots.cs).
builder.Services.AddBots();
// Company templates: what one kind of company gets, exported to a file (CompanyTemplates.cs, TemplateFiles.cs).
builder.Services.AddCompanyTemplates();
builder.Services.AddSingleton<Inventories>();
builder.Services.AddSingleton<IWakeSender, WakeSender>();
builder.Services.AddSingleton<Waker>();
builder.Services.AddSingleton<DeviceScripts>();
builder.Services.AddSingleton<DeviceApps>();
builder.Services.AddSingleton<SoftwareGroups>();
builder.Services.AddSingleton<DeviceJobs>();
// Per-computer activity for the side panel (DeviceActivity.cs). It subscribes to job completion, so it is created at startup.
builder.Services.AddSingleton<DeviceActivity>();
builder.Services.AddSingleton<Tools>();
builder.Services.AddSingleton<Workflows>();
// Jobs: steps on computers or this server, once or on a schedule (Jobs.cs, JobSchedule.cs, JobRuns.cs).
builder.Services.AddSingleton<Jobs>();
builder.Services.AddSingleton<JobHistory>();
builder.Services.AddSingleton<SetupStore>();
builder.Services.AddSingleton<Imaging>();
// The computers Windows is being installed on (Installs.cs, InstallsApi.cs).
builder.Services.AddSingleton<Installs>();
// Boot media, and the new computers started from it (BootMedia.cs, NewComputers.cs, BootApi.cs).
builder.Services.AddSingleton<IBootTools, BootTools>();
builder.Services.AddSingleton<BootMedia>();
builder.Services.AddSingleton<NewComputers>();
builder.Services.AddSingleton<HelloLimiter>();
builder.Services.AddSingleton<Images>();
builder.Services.AddSingleton<JobRunner>();
builder.Services.AddHostedService<JobsWorker>();
builder.Services.AddSingleton<JoinLimiter>();
builder.Services.AddSingleton<JoinRequests>();
builder.Services.AddSingleton<CheckIns>();
builder.Services.AddSingleton<VouchLimiter>();

// Notes on computers, Active Directory objects and GPOs (Notes.cs).
builder.Services.AddSingleton<Notes>();
// Fields on computers: what a computer can't tell by itself, such as its asset tag (Fields.cs).
builder.Services.AddSingleton<Fields>();

// The user tools: Active Directory and Windows accounts (UsersApi.cs).
builder.Services.AddUserTools();
builder.Services.AddSync();
builder.Services.AddSingleton<Links>();
builder.Services.AddSingleton<LinkOpens>();
builder.Services.AddSingleton<LinkLayouts>();
// The admin portals' own icons, pulled from their sites once and kept (PortalIcons.cs).
builder.Services.AddSingleton<IPortalSites, PortalSites>();
builder.Services.AddSingleton<PortalIcons>();

// sensors, and the alerts they send
builder.Services.AddSingleton<SensorLogins>();
builder.Services.AddSingleton<ISensorProbe, NetworkProbe>();
builder.Services.AddSingleton<Mail>();
builder.Services.AddSingleton<IMailSender>(services => services.GetRequiredService<Mail>());
builder.Services.AddSingleton<IChannelSender, ChannelSender>();
builder.Services.AddSingleton<Banners>();
builder.Services.AddSingleton<Channels>();
builder.Services.AddSingleton<Alerts>();
// Ask IT for help from the client (HelpRequests.cs): settings, and forwarding requests to the chosen notifications.
builder.Services.AddSingleton<HelpRequests>();
builder.Services.AddHostedService<AlertWatch>();
builder.Services.AddHostedService<AlertRetry>();
builder.Services.AddSingleton<Sensors>();
builder.Services.AddHostedService<SensorWorker>();
// The Activity report by email on a schedule, when it's turned on (Reports.cs).
builder.Services.AddSingleton<Reports>();
builder.Services.AddHostedService<ReportWorker>();
// jobs and workflows for people
builder.Services.AddSingleton<PersonJobs>();
builder.Services.AddSingleton<PersonPlans>();
builder.Services.AddSingleton<PlanTimes>();
builder.Services.AddSingleton<PersonPlanView>();
builder.Services.AddSingleton<PersonStepRunner>();
builder.Services.AddSingleton<PersonPlanRunner>();
builder.Services.AddHostedService<PersonPlanWorker>();
// print queues and what was printed
builder.Services.AddPrintQueues();
builder.Services.AddEventAlerts();
builder.Services.AddSingleton<Watching>();
builder.Services.AddSingleton<Recovery>();
// Domain health › On each DC: security settings read from each domain controller (DcSettings.cs).
builder.Services.AddDcSettings();
// Network: every device on the network ranges, found by a ping sweep and identified (NetworkScan.cs).
builder.Services.AddNetworkScan();
builder.Services.AddSingleton<UserKeys>();
// Each person's own Overview, and how busy the servers on it are (Dashboard.cs).
builder.Services.AddSingleton<Dashboards>();
builder.Services.AddSingleton<ServerLoads>();
builder.Services.AddSingleton<Pictures>();
// Console addresses added in Settings: their DNS aliases, and their own certificate served by SNI (ConsoleNames.cs, ConsoleDns.cs).
builder.Services.AddSingleton<IConsoleDns>(_ => OperatingSystem.IsWindows() && !Product.InContainer ? new WindowsConsoleDns() : new NoConsoleDns());
builder.Services.AddSingleton<INamesCertificate>(services => OperatingSystem.IsWindows() && !Product.InContainer
    ? new StoreNamesCertificate(services.GetRequiredService<IConfiguration>(), services.GetRequiredService<DataFolder>().Path, () => services.GetRequiredService<IConsoleDns>().Domain)
    : new NoNamesCertificate());
builder.Services.AddSingleton<IInstallName, RegistryInstallName>();
builder.Services.AddSingleton<ConsoleNames>();
INamesCertificate? named = null; // there once the services are built
if (OperatingSystem.IsWindows() && !Product.InContainer)
{
    builder.WebHost.ServeNames(name => named?.For(name));
}

var app = builder.Build();
app.Services.GetRequiredService<DeviceActivity>();
named = app.Services.GetRequiredService<INamesCertificate>();
_ = app.Services.GetRequiredService<SettingsStore>().Current; // the lab's name is in alerts from the start (Product.Lab)

// --add-admin: a local administrator for when nobody can sign in, then it exits.
if (app.AddAdminCommand(args) is int added)
{
    return added;
}

// --reset-mfa: takes MFA off an account whose phone is gone, then it exits.
if (app.ResetMfaCommand(args) is int reset)
{
    return reset;
}

// --unlock: unlocks a name locked after too many wrong passwords, then it exits.
if (app.UnlockCommand(args) is int unlocked)
{
    return unlocked;
}

// --add-bot: adds a Discord or Slack bot from its token, then it exits.
if (app.AddBotCommand(args) is int botted)
{
    return botted;
}

// --setup-code: prints the code that setting Rabbid Lab up from another computer takes, then it exits.
if (SetupCode.Command(app, args) is int coded)
{
    return coded;
}
// Not set up yet: the setup code is in the log from the start (SetupCode.cs).
app.Services.GetRequiredService<SetupCode>().Announce(app.Logger);

// X-Forwarded-Proto and -For from trusted proxies only (PlainHttp.cs), before anything reads them.
app.UseForwardedHeaders();
app.UseRedirectPort(redirect);
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; font-src 'self'; "
        + "connect-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";
    headers["Referrer-Policy"] = "same-origin";
    headers.XContentTypeOptions = "nosniff";
    // HTTPS on port 443 by a name: the browser uses only HTTPS for it from now on (SignIn.Hsts says when).
    if (SignIn.Hsts(context.Request))
    {
        headers.StrictTransportSecurity = "max-age=31536000";
    }
    var path = context.Request.Path;
    if (path.StartsWithSegments("/api"))
    {
        headers.CacheControl = "no-store";
    }
    else if (path == "/" || path.Value?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) == true)
    {
        headers.CacheControl = "no-cache"; // pages are checked each time, so an update shows straight away
    }
    await next();
});
app.UseSignIn();
app.UsePreviews();
// A computer in a group where someone's roles have no level is answered as if it weren't there, on every route that names it (DeviceGroups.Hidden).
app.Use(async (context, next) =>
{
    if (DeviceGroups.Hidden(context))
    {
        await DeviceGroups.Gone().ExecuteAsync(context);
        return;
    }
    await next(context);
});
// Marks Rabbid Lab as in use so an update waits instead of installing by itself (UpdateEngine.InUse). Only a signed-in person counts, not background polling or client check-ins (SignIn.Working).
app.Use(async (context, next) =>
{
    if (SignIn.Working(context))
    {
        context.RequestServices.GetRequiredService<UpdateEngine>().InUse();
    }
    await next(context);
});
// Dev: its icon (with a DEV band) and DEV tag (edition-dev.css; the release's edition.css is empty).
if (Product.Dev)
{
    app.Use((context, next) =>
    {
        var path = context.Request.Path;
        if (path == "/favicon.svg")
        {
            context.Request.Path = "/favicon-dev.svg";
        }
        else if (path == "/Assets/edition.css")
        {
            context.Request.Path = "/Assets/edition-dev.css";
        }
        return next(context);
    });
}
app.UseDefaultFiles();
// Static files revalidate on every request (304 when unchanged), so a new version's pages load without a hard refresh.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache",
});
app.MapGet("/api/health", () => Results.Ok(new { ok = true })); // open, for Docker's health check
app.MapThemesApi();
app.MapSignIn();
app.MapCompanySignIn();
app.MapStatusApi();
app.MapConsoleAddressApi(redirect, also);
app.MapConsoleAlsoApi(also);
app.MapConsoleNamesApi();
app.MapActivityApi();
app.MapReportsApi();
app.MapSessionsApi();
app.MapRolesApi();
app.MapPreviews();
app.MapMfaApi();
app.MapClientsApi();
app.MapCheckInApi();
app.MapInventoryApi();
app.MapHelpRequestsApi();
app.MapGroupsApi();
app.MapPoliciesApi();
app.MapProcessesApi();
app.MapShellApi();
app.MapEventsApi();
app.MapServicesApi();
app.MapFilesApi();
app.MapRegistryApi();
app.MapDrivesApi();
app.MapScreenApi();
app.MapDevicesApi();
app.MapConfirmApi();
app.MapScriptsApi();
app.MapWorkflowsApi();
app.MapWmiApi();
app.MapSoftwareApi();
app.MapJobsApi();
app.MapImagingApi();
app.MapBootApi();
app.MapImagesApi();
app.MapInstallsApi();
app.MapUsersApi();
app.MapServiceAccountApi();
app.MapGivenApi();
app.MapDirectoryExtrasApi();
app.MapSyncApi();
app.MapGroupPolicyApi();
app.MapNotesApi();
app.MapFieldsApi();

app.MapDirectoryActionsApi();
app.MapPrintQueuesApi();
app.MapEventAlertsApi();
app.MapWatchingApi();
app.MapNetBlocksApi();
app.MapClientSessionsApi();
app.MapRecoveryApi();
app.MapDcSettingsApi();
app.MapNetworkApi();
app.MapUserKeys();
app.MapDashboardApi();
app.MapPictures();
app.MapPeopleApi();
app.MapQueueApi();
app.MapChangesApi();
app.MapLinksApi();
app.MapCloudApi();
app.MapConnectedAppsApi();
app.MapBotsApi();
app.MapCompanyTemplatesApi();
app.MapSensorsApi();
app.MapDevToolsApi();
app.MapBrandApi();
app.MapAlertsApi();
app.MapChannelsApi();
app.MapBannersApi();
app.MapUpdateApi();

// One-time migrations at start: alert rules seeded from the old alert settings, link-watching sensors marked, and sensors on the default times set to follow their rule (Alerts.cs).
var atStart = app.Services.GetRequiredService<Sensors>();
app.Services.GetRequiredService<Alerts>().Seed(atStart.StartAlerts(), app.Services.GetRequiredService<Channels>().Defaults());
atStart.Settle(app.Services.GetRequiredService<Links>().All().Where(l => l.Sensor is not null).Select(l => l.Sensor!));

// Tiers became groups (1.1.539): computers, workflows and watched programs that were set to a tier move to the group it became, once.
DeviceGroups.FromTiers(app.Services);

// A job had one group and can have several now (1.1.581).
app.Services.GetRequiredService<Jobs>().GroupToGroups();

// Workflows had steps and schedules of their own, which are jobs now (1.1.587).
WorkflowJobs.Convert(app.Services);

// Workflows for people had steps too, and offboarding was a page of its own (1.1.588).
PeopleStart.Make(app.Services);

// Device policies (1.1.540): the first time, the two starting policies are made as the lab-wide settings were (the uninstall lock, Ask IT for help and its pictures, the time before a quiet computer is alerted on).
DevicePolicies.FromSettings(app.Services);

// The name Setup was given for people's computers goes into the settings, and this server's entry in Installed apps follows it (InstallEntry).
InstallEntry.Start(app.Services.GetRequiredService<SettingsStore>());

// The certificates for added console addresses, checked now and once a day (ConsoleNames.RenewDaily).
app.Services.GetRequiredService<ConsoleNames>().RenewDaily(app.Logger);

app.Run();
return 0;

/// <summary>Lets the tests start the app.</summary>
public partial class Program
{
}
