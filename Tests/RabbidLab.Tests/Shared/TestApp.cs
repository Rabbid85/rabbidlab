using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbidLab.Server;
using RabbidLab.Updater;

namespace RabbidLab.Tests;

/// <summary>Rabbid Lab on a folder of its own, with a fake for everything outside of it</summary>
public sealed class TestApp(string data) : WebApplicationFactory<Program>
{
    // their rounds would come in between what a test does, so a test does each round itself
    private static readonly Type[] QuietWorkers =
    [
        typeof(AlertRetry),
        typeof(AlertWatch),
        typeof(ConnectedAppsWorker),
        typeof(JobsWorker),
        typeof(NetworkWatch),
        typeof(PersonPlanWorker),
        typeof(PrintHistoryWorker),
        typeof(ReportWorker),
        typeof(SensorWorker),
        typeof(ServiceAccountWatch),
    ];

    private static readonly ConditionalWeakTable<HttpClient, TestApp> Pages = [];

    // by data folder, so the phones are still there when a test starts Rabbid Lab again
    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> SecretsByData = new();
    private static readonly ConcurrentDictionary<string, Dictionary<string, long>> StepsByData = new();

    public FakeAdminGroups AdminGroups { get; } = new();

    public FakeAlsoPort AlsoPort { get; } = new();

    public FakeAppWeb AppWeb { get; } = new();

    public FakeBootTools Boot { get; } = new(data);

    public FakeBotPlatform BotPlatform { get; } = new();

    public FakeBotWeb BotWeb { get; } = new();

    public FakeClock Clock { get; } = new();

    public FakeCompany Company { get; } = new();

    public FakeConsoleDns Dns { get; } = new();

    public FakeDirectory Directory { get; } = new();

    public FakeDirectoryTools Tools { get; } = new();

    public FakeDomainFinder Finder { get; } = new();

    public FakeHereClient Here { get; } = new();

    public FakeChannelSender Hooks { get; } = new();

    public FakeInstallerShare Installers { get; } = new();

    public FakeInstallName Install { get; } = new();

    public FakeMail Mail { get; } = new();

    public FakeMicrosoft Microsoft { get; } = new();

    public FakeNamesCertificate Named { get; } = new();

    public FakeNetProbe Net { get; } = new();

    public FakePortalSites Portals { get; } = new();

    public FakePrinterSnmp PrinterSnmp { get; } = new();

    public FakePrintServerProbe PrintProbe { get; } = new();

    public FakeProbe Probe { get; } = new();

    public FakeSecurityLog SecurityLog { get; } = new();

    public FakeUpdateSource Updates { get; } = new();

    public FakeWakeSender Wake { get; } = new();

    public FakeWindowsAccounts Windows { get; } = new();

    /// <summary>opens the domain behind the pages, set it before the first request</summary>
    public LdapOpener? Ldap { get; set; }

    /// <summary>a worker the test needs, the rest do nothing unless a test tells them to</summary>
    public Type? Worker { get; set; }

    /// <summary>what one test swaps on top of that, set it before the first request</summary>
    public Action<IServiceCollection>? MoreSwaps { get; set; }

    /// <summary>where requests come from, null is this computer</summary>
    public IPAddress? From { get; set; }

    /// <summary>every account's MFA secret, by its name</summary>
    public Dictionary<string, string> MfaSecrets => SecretsByData.GetOrAdd(data, _ => []);

    /// <summary>an alert watcher that looks when a test says so, it hears of sign-ins from now on</summary>
    public AlertWatch StartAlertWatch()
    {
        var watch = ActivatorUtilities.CreateInstance<AlertWatch>(Services);
        watch.Listen();
        return watch;
    }

    /// <summary>a browser that types MFA codes by itself</summary>
    public HttpClient Page()
    {
        var page = CreateDefaultClient(new Uri("http://localhost"), new AutoMfa(this), new CookieContainerHandler());
        return Known(page);
    }

    /// <summary>a browser that gets every answer as it is</summary>
    public HttpClient RawPage() => Known(CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));

    /// <summary>which app made this browser, null when a test made it by hand</summary>
    public static TestApp? Of(HttpClient page) => Pages.TryGetValue(page, out var app) ? app : null;

    /// <summary>an administrator the first time, that account from then on</summary>
    public async Task<HttpClient> SignedIn(string username = "admin", string password = "correct horse", bool confirmed = true)
    {
        var page = Page();
        var setup = await page.PostAsJsonAsync("/api/setup/local", new { username, password });
        if (!setup.IsSuccessStatusCode)
        {
            await page.PostAsJsonAsync("/api/signin", new { username, password }).Ok();
        }

        if (confirmed)
        {
            await page.Confirm(password);
        }

        return page;
    }

    /// <summary>signed in as an administrator, and computers that join need no approval</summary>
    public async Task<HttpClient> Admin()
    {
        var admin = await SignedIn();
        await admin.LetComputersIn();
        return admin;
    }

    /// <summary>moves the clock on with a page open, so its session stays</summary>
    public async Task Later(HttpClient page, int minutes)
    {
        for (var left = minutes; left > 0; left -= 2)
        {
            Clock.Advance(TimeSpan.FromMinutes(Math.Min(2, left)));
            await page.GetAsync("/api/confirm").Ok();
        }
    }

    /// <summary>minutes pass and the sensors are checked, as their worker does</summary>
    public async Task Minutes(int count = 1)
    {
        for (var minute = 0; minute < count; minute++)
        {
            Clock.Advance(TimeSpan.FromMinutes(1));
            await Services.GetRequiredService<Sensors>().Tick(CancellationToken.None);
        }
    }

    /// <summary>the code on that account's phone, and a new one every time</summary>
    public string MfaCode(string username)
    {
        var account = username.ToLowerInvariant();
        var steps = StepsByData.GetOrAdd(data, _ => []);
        var now = Totp.Step(Clock.GetUtcNow());
        var step = steps.TryGetValue(account, out var last) ? Math.Max(now, last + 1) : now;

        // no code works twice, and only the next one works early
        if (step > now + 1)
        {
            Clock.Advance(TimeSpan.FromSeconds((step - now - 1) * 30));
        }

        steps[account] = step;
        return Totp.Code(MfaSecrets[account], step);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataPath", data);
        builder.ConfigureTestServices(services =>
        {
            services.Swap<TimeProvider>(Clock);
            SwapDirectory(services);
            SwapNetwork(services);
            SwapWindows(services);
            SwapWeb(services);
            services.AddSingleton<IStartupFilter>(new FromAddress(() => From));

            services.RemoveWorkers([.. QuietWorkers.Where(worker => worker != Worker)]);
            MoreSwaps?.Invoke(services);
        });
    }

    private void SwapDirectory(IServiceCollection services)
    {
        services.Swap<IDirectory>(Directory);
        services.Swap<IDirectoryTools>(Tools);
        services.Swap<IDomainFinder>(Finder);
        services.Swap<IAdminGroups>(AdminGroups);

        // without AsComputer it would read the domain this computer is in
        services.RemoveAll<DirectoryTools>();
        services.AddSingleton(provider => provider.ToolsOn(Ldap));
    }

    private void SwapNetwork(IServiceCollection services)
    {
        services.Swap<INetProbe>(Net);
        services.Swap<ISensorProbe>(Probe);
        services.Swap<IPrintServerProbe>(PrintProbe);
        services.Swap<IPrinterSnmp>(PrinterSnmp);
        services.Swap<IWakeSender>(Wake);
        services.Swap<IConsoleDns>(Dns);
    }

    private void SwapWindows(IServiceCollection services)
    {
        services.Swap<IWindowsAccounts>(Windows);
        services.Swap<ISecurityLog>(SecurityLog);
        services.Swap<IHereClient>(Here);
        services.Swap<InstallerShare>(Installers);
        services.Swap<IBootTools>(Boot);
        services.Swap<IAlsoPort>(AlsoPort);
        services.Swap<INamesCertificate>(Named);
        services.Swap<IInstallName>(Install);
    }

    private void SwapWeb(IServiceCollection services)
    {
        services.Swap<IUpdateSource>(Updates);
        services.Swap<IMailSender>(Mail);
        services.Swap<IChannelSender>(Hooks);
        services.Swap<IPortalSites>(Portals);
        services.Swap(new CloudHttp(Microsoft));
        services.Swap(new AppHttp(AppWeb));
        services.Swap(new CompanyHttp(Company));

        // Slack and Teams are the real ones on a fake web
        services.Swap<IBotPlatform>(BotPlatform);
        services.AddSingleton<IBotPlatform, SlackPlatform>();
        services.AddSingleton<IBotPlatform, TeamsPlatform>();
        services.Swap(new BotHttp(BotWeb));
    }

    private HttpClient Known(HttpClient page)
    {
        page.DefaultRequestHeaders.Add("X-Rabbid-Lab", "1");
        Pages.AddOrUpdate(page, this);
        return page;
    }
}
