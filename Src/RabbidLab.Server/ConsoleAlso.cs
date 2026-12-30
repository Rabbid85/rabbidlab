using System.Net.Sockets;

namespace RabbidLab.Server;

/// <summary>the console on port 443 as well, so its address needs no port. Only for an HTTPS console installed by Setup</summary>
public static class ConsoleAlso
{
    public const int Port = 443;

    /// <summary>Can: it makes sense here. Listening: we have the port. Taken: it's on, but another program has the port</summary>
    public sealed record Plan(bool Can, bool Wanted, bool Listening, bool Taken, int Port = ConsoleAlso.Port)
    {
        internal Socket? Held { get; init; }
    }

    public sealed record AlsoForm(bool On);

    public static bool Fits(string? scheme, int port, int also = Port) => scheme == "https" && port != also;

    /// <summary>only a test uses another port than 443</summary>
    public static Plan PlanAlso(this WebApplicationBuilder builder, Func<bool> isWanted, int port = Port)
    {
        var console = ConsoleAddress.ParseUrl(builder.Configuration["Kestrel:Endpoints:Console:Url"]);
        var canUse = OperatingSystem.IsWindows()
            && !Product.InContainer
            && console is not null
            && Fits(console.Scheme, console.Port, port);
        if (!canUse || !isWanted())
        {
            return new Plan(canUse, false, false, false, port);
        }

        var held = HeldPort.Bind(port);
        return new Plan(true, true, held is not null, held is null, port) { Held = held };
    }

    /// <summary>a second endpoint with the console's own certificate</summary>
    public static void AddAlso(this WebApplicationBuilder builder, Plan plan)
    {
        if (plan.Held is null)
        {
            return;
        }

        var settings = new Dictionary<string, string?> { ["Kestrel:Endpoints:Web:Url"] = $"https://*:{plan.Port}" };
        var certificate = builder.Configuration.GetSection("Kestrel:Endpoints:Console:Certificate");
        foreach (var (key, value) in certificate.AsEnumerable(makePathsRelative: true))
        {
            if (value is not null)
            {
                settings[$"Kestrel:Endpoints:Web:Certificate:{key}"] = value;
            }
        }

        builder.Configuration.AddInMemoryCollection(settings);
        HeldPort.GiveToKestrel(builder.Services, plan.Port, plan.Held);
    }

    public static void MapConsoleAlsoApi(this WebApplication app, Plan plan)
    {
        app.MapPost("/api/console/443", (AlsoForm form, HttpContext context, IAlsoPort port, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.ConsoleAddresses) is { } refused)
            {
                return refused;
            }

            if (!plan.Can)
            {
                var error = "Port 443 is available only for an HTTPS console installed by Setup on Windows.";
                return Results.Json(new { error }, statusCode: StatusCodes.Status409Conflict);
            }

            port.Want(form.On);
            if (form.On)
            {
                log.Record(context, "settings", "console.443.on", $"Enabled port {Port} for the console, in addition to its own port");
            }
            else
            {
                log.Record(context, "settings", "console.443.off", $"Disabled port {Port} for the console");
            }

            return Results.Ok(new { on = form.On, restarting = port.Restart() });
        });
    }
}
