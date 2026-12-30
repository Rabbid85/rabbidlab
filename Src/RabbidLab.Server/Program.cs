using RabbidLab.Server;

if (args.Contains("--health"))
{
    return await HealthCheck.Run();
}

if (args.Length >= 2 && args[0] == "--open")
{
    return await Opener.Open(args[1]);
}

var builder = WebApplication.CreateBuilder(args);
builder.AddHost();
builder.Services.AddBasics();
builder.AddUpdateEngine();

// port 443 first, the redirect from port 80 has to know where to send people
var also = builder.PlanAlso(InstalledAlsoPort.IsWanted);
builder.Services.AddSingleton<IAlsoPort, InstalledAlsoPort>();
var redirect = builder.AddRedirectPort(also.Listening ? ConsoleAlso.Port : null);
builder.AddAlso(also);

builder.Services.AddFeatures();

// filled in once there are services, no browser can ask before that
INamesCertificate? names = null;
if (ServerServices.HasOwnCertificates)
{
    builder.WebHost.ServeNames(name => names?.For(name));
}

var app = builder.Build();
names = app.Services.GetRequiredService<INamesCertificate>();

// both have to be there from the start, one listens for finished jobs and the other has the lab's name
app.Services.GetRequiredService<DeviceActivity>();
_ = app.Services.GetRequiredService<SettingsStore>().Current;

if (app.RunCommand(args) is { } exitCode)
{
    return exitCode;
}

app.Services.GetRequiredService<SetupCode>().Announce(app.Logger);
app.UsePipeline(redirect);
app.MapRoutes(redirect, also);
app.Services.ConvertOldData();
InstallEntry.Start(app.Services.GetRequiredService<SettingsStore>());
app.Services.GetRequiredService<ConsoleNames>().RenewDaily(app.Logger);

app.Run();
return 0;

/// <summary>so the tests can start the app</summary>
public partial class Program
{
}
