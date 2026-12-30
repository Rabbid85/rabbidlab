using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel;

namespace RabbidLab.Server;

public static class ConsoleNamesApi
{
    public static void MapConsoleNamesApi(this WebApplication app)
    {
        app.MapPost("/api/console/names/look", Look);
        app.MapPost("/api/console/names/check", Check);
        app.MapPost("/api/console/names", Add);
        app.MapPost("/api/console/names/remove", Remove);
        app.MapPost("/api/console/names/hide", Hide);
        app.MapPost("/api/console/names/show", ShowHidden);
    }

    /// <summary>a browser asking for an added name gets that name's certificate, everybody else the console's own</summary>
    public static void ServeNames(this IWebHostBuilder host, Func<string?, X509Certificate2?> forName)
    {
        void Pick(EndpointConfiguration endpoint)
        {
            if (endpoint.IsHttps && endpoint.HttpsOptions.ServerCertificate is { } own)
            {
                endpoint.HttpsOptions.ServerCertificateSelector = (_, name) => forName(name) ?? own;
            }
        }

        host.ConfigureKestrel((context, kestrel) =>
            kestrel.Configure(context.Configuration.GetSection("Kestrel"))
                .Endpoint("Console", Pick)
                .Endpoint("Web", Pick));
    }

    private static IResult Look(NameForm form, HttpContext context, ConsoleNames names) =>
        Access.RefuseUnless(context, Permissions.ConsoleAddresses) ?? Results.Ok(names.Look(form.Name));

    private static IResult Check(NameForm form, HttpContext context, ConsoleNames names)
    {
        if (Access.RefuseUnless(context, Permissions.ConsoleAddresses) is { } refused)
        {
            return refused;
        }

        var (ok, message) = names.Check(form);
        return Results.Ok(new { ok, message });
    }

    private static IResult Add(NameForm form, HttpContext context, ConsoleNames names, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.ConsoleAddresses) is { } refused)
        {
            return refused;
        }

        var (change, problem) = names.Add(form, ActivityLog.Who(context));
        if (change is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var withAlias = change.Steps.Exists(s => s.Title == "Alias added in DNS") ? ", with its alias in DNS" : "";
        log.Record(context, "settings", "console.name.add", $"Added the console address {change.Full}{withAlias}", target: change.Full);
        return Results.Ok(new { full = change.Full, steps = change.Steps });
    }

    private static IResult Remove(NameForm form, HttpContext context, ConsoleNames names, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.ConsoleAddresses) is { } refused)
        {
            return refused;
        }

        var (change, problem) = names.Remove(form);
        if (change is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var andAlias = change.Steps.Exists(s => s.Title == "Out of DNS") ? " and its alias in DNS" : "";
        log.Record(context, "settings", "console.name.remove", $"Removed the console address {change.Full}{andAlias}", target: change.Full);
        return Results.Ok(new { full = change.Full, steps = change.Steps });
    }

    private static IResult Hide(NameForm form, HttpContext context, ConsoleNames names, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.ConsoleAddresses) is { } refused)
        {
            return refused;
        }

        if (!names.Hide(form.Name))
        {
            return Results.BadRequest(new { error = "Select an address to remove from the list." });
        }

        log.Record(context, "settings", "console.name.hide", $"Removed {form.Name} from the console address list", target: form.Name);
        return Results.Ok(new { });
    }

    private static IResult ShowHidden(HttpContext context, ConsoleNames names, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.ConsoleAddresses) is { } refused)
        {
            return refused;
        }

        names.ShowHidden();
        log.Record(context, "settings", "console.name.show", "Restored this computer's addresses to the console address list");
        return Results.Ok(new { });
    }
}
