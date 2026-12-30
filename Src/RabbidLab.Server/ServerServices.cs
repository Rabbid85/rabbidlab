using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;
using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>everything the server is made of. Background workers start in the order they're added</summary>
public static class ServerServices
{
    /// <summary>the Windows service, and where to listen</summary>
    public static void AddHost(this WebApplicationBuilder builder)
    {
        builder.Host.UseWindowsService(options => options.ServiceName = Product.Name);
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        if (OperatingSystem.IsWindows() && Product.Dev)
        {
            // its own name in the event log, uninstalling Dev leaves the release's entries alone
#pragma warning disable CA1416 // the lambda only runs on Windows
            builder.Services.Configure<EventLogSettings>(settings => settings.SourceName = Product.Name);
#pragma warning restore CA1416
        }

        // Setup puts the port and the certificate in console.json
        builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "console.json"), optional: true, reloadOnChange: false);
        var hasUrls = !string.IsNullOrEmpty(builder.Configuration["urls"])
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS"))
            || builder.Configuration.GetSection("Kestrel:Endpoints").Exists();
        if (!hasUrls)
        {
            builder.WebHost.UseUrls($"http://+:{Product.DefaultPort}");
        }
    }

    /// <summary>the data folder and what the rest is built on</summary>
    public static void AddBasics(this IServiceCollection services)
    {
        services.AddSingleton(provider => DataFolder.Resolve(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<ILoggerFactory>().CreateLogger<DataFolder>()));
        AddKeys(services);
        services.AddSingleton<SettingsStore>();
        services.AddProxies();
        services.AddSingleton<ActivityLog>();
        services.AddSingleton<ServerStatus>();
        services.AddHttpClient();
        services.AddResponseCompression(options => options.EnableForHttps = true);
        services.Configure<HostOptions>(options =>
        {
            // one broken worker shouldn't take the console down
            options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;

            // an update waits for the service to stop
            options.ShutdownTimeout = TimeSpan.FromSeconds(10);
        });
    }

    /// <summary>checks GitHub, verifies a new release and installs it</summary>
    public static void AddUpdateEngine(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        builder.AddUpdates();
        services.AddSingleton(new UpdateOptions { CheckWhileOpen = TimeSpan.FromMinutes(Product.Dev ? 1 : 5) });
        services.AddSingleton<InstallerRunner>();
        services.AddSingleton<IInstallerRunner, ConsoleInstallerRunner>();
        services.AddSingleton<IUpdateHost, ConsoleUpdateHost>();
        services.AddSingleton<UpdateEngine>();
        services.AddHostedService<UpdateWorker>();
    }

    public static void AddFeatures(this IServiceCollection services)
    {
        services.AddSignIn();
        services.AddSingleton(_ => new CompanyHttp());
        services.AddSingleton<CompanySignIn>();

        AddClients(services);
        AddCloud(services);
        AddDevices(services);
        AddJobs(services);

        services.AddSingleton<Notes>();
        services.AddSingleton<Fields>();
        services.AddUserTools();
        services.AddSync();

        AddLinks(services);
        AddSensorsAndAlerts(services);
        AddPeopleJobs(services);

        services.AddPrintQueues();
        services.AddEventAlerts();
        services.AddSingleton<Watching>();
        services.AddSingleton<Recovery>();
        services.AddDcSettings();
        services.AddNetworkScan();
        services.AddSingleton<UserKeys>();
        services.AddSingleton<Dashboards>();
        services.AddSingleton<ServerLoads>();
        services.AddSingleton<HelpAsked>();
        services.AddSingleton<Pictures>();

        AddConsoleNames(services);
    }

    // on Windows only this service account can read the keys, a copied data folder is no use to anybody
    private static void AddKeys(IServiceCollection services)
    {
        var keys = services.AddDataProtection().SetApplicationName(Product.Name);
        if (OperatingSystem.IsWindows())
        {
            keys.ProtectKeysWithDpapi();
        }

        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(provider =>
        {
            var folder = new DirectoryInfo(Path.Combine(provider.GetRequiredService<DataFolder>().Path, "Keys"));
            var logs = provider.GetRequiredService<ILoggerFactory>();
            return new ConfigureOptions<KeyManagementOptions>(options => options.XmlRepository = new FileSystemXmlRepository(folder, logs));
        });
    }

    private static void AddClients(IServiceCollection services)
    {
        services.AddSingleton<Clients>();
        services.AddSingleton<ClientRollout>();
        services.AddSingleton<DeviceGroups>();
        services.AddSingleton<BlockRequests>();
        services.AddSingleton<DevicePolicies>();
        services.AddSingleton<ServerIdentity>();
        services.AddSingleton<IHereClient, HereClient>();
    }

    private static void AddCloud(IServiceCollection services)
    {
        services.AddSingleton(_ => new CloudHttp());
        services.AddSingleton<MicrosoftCloud>();
        services.AddConnectedApps();
        services.AddBots();
        services.AddCompanyTemplates();
    }

    private static void AddDevices(IServiceCollection services)
    {
        services.AddSingleton<Inventories>();
        services.AddSingleton<IWakeSender, WakeSender>();
        services.AddSingleton<Waker>();
        services.AddSingleton<DeviceScripts>();
        services.AddSingleton<RolesView>();
        services.AddSingleton<DeviceApps>();
        services.AddSingleton<SoftwareGroups>();
        services.AddSingleton<DeviceJobs>();
        services.AddSingleton<DeviceActivity>();
        services.AddSingleton<Tools>();
    }

    private static void AddJobs(IServiceCollection services)
    {
        services.AddSingleton<Workflows>();
        services.AddSingleton<Jobs>();
        services.AddSingleton<JobHistory>();

        services.AddSingleton<SetupStore>();
        services.AddSingleton<Imaging>();
        services.AddSingleton<Installs>();
        services.AddSingleton<IBootTools, BootTools>();
        services.AddSingleton<BootMedia>();
        services.AddSingleton<NewComputers>();
        services.AddSingleton<HelloLimiter>();
        services.AddSingleton<Images>();

        services.AddSingleton<JobRunner>();
        services.AddHostedService<JobsWorker>();

        services.AddSingleton<JoinLimiter>();
        services.AddSingleton<JoinRequests>();
        services.AddSingleton<CheckIns>();
        services.AddSingleton<VouchLimiter>();
    }

    private static void AddLinks(IServiceCollection services)
    {
        services.AddSingleton<Links>();
        services.AddSingleton<LinkOpens>();
        services.AddSingleton<LinkLayouts>();
        services.AddSingleton<IPortalSites, PortalSites>();
        services.AddSingleton<PortalIcons>();
    }

    private static void AddSensorsAndAlerts(IServiceCollection services)
    {
        services.AddSingleton<SensorLogins>();
        services.AddSingleton<ISensorProbe, NetworkProbe>();
        services.AddSingleton<Mail>();
        services.AddSingleton<IMailSender>(provider => provider.GetRequiredService<Mail>());
        services.AddSingleton<IChannelSender, ChannelSender>();
        services.AddSingleton<Banners>();
        services.AddSingleton<Channels>();
        services.AddSingleton<ChannelUses>();
        services.AddSingleton<Alerts>();
        services.AddSingleton<HelpRequests>();
        services.AddHostedService<AlertWatch>();
        services.AddHostedService<AlertRetry>();
        services.AddSingleton<Sensors>();
        services.AddHostedService<SensorWorker>();
        services.AddSingleton<Reports>();
        services.AddHostedService<ReportWorker>();
    }

    private static void AddPeopleJobs(IServiceCollection services)
    {
        services.AddSingleton<PersonJobs>();
        services.AddSingleton<PersonPlans>();
        services.AddSingleton<PlanTimes>();
        services.AddSingleton<PersonPlanView>();
        services.AddSingleton<PersonStepRunner>();
        services.AddSingleton<PersonPlanRunner>();
        services.AddHostedService<PersonPlanWorker>();
    }

    private static void AddConsoleNames(IServiceCollection services)
    {
        services.AddSingleton<IConsoleDns>(_ => HasOwnCertificates ? new WindowsConsoleDns() : new NoConsoleDns());
        services.AddSingleton<INamesCertificate>(provider => HasOwnCertificates
            ? new StoreNamesCertificate(
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<DataFolder>().Path,
                () => provider.GetRequiredService<IConsoleDns>().Domain)
            : new NoNamesCertificate());
        services.AddSingleton<IInstallName, RegistryInstallName>();
        services.AddSingleton<ConsoleNames>();
    }

    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    internal static bool HasOwnCertificates => OperatingSystem.IsWindows() && !Product.InContainer;
}
