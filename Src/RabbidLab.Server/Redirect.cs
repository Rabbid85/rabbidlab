using System.Net;

namespace RabbidLab.Server;

/// <summary>port 80 sends people to the console's real address, when Setup asked for it</summary>
public static class Redirect
{
    /// <summary>To is the console's port, Taken means another program has the redirect port</summary>
    public sealed record Plan(int Port, string Scheme, int To, bool Taken);

    /// <summary>to is 443 when the console answers there as well, that address needs no port in it</summary>
    public static Plan? AddRedirectPort(this WebApplicationBuilder builder, int? to = null)
    {
        var port = builder.Configuration.GetValue<int>("Redirect:Port");
        var console = ConsoleAddress.ParseUrl(builder.Configuration["Kestrel:Endpoints:Console:Url"]);
        if (port <= 0 || console is null || console.Port == port)
        {
            return null;
        }

        var held = HeldPort.Bind(port);
        var plan = new Plan(port, console.Scheme, to ?? console.Port, held is null);
        if (held is not null)
        {
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(port));
            HeldPort.GiveToKestrel(builder.Services, port, held);
        }
        else if (OperatingSystem.IsWindows() && !Product.InContainer)
        {
            builder.Services.AddSingleton(services => new RedirectByName(
                plan,
                services.GetRequiredService<ConsoleNames>(),
                services.GetRequiredService<ILogger<RedirectByName>>()));
            builder.Services.AddHostedService(services => services.GetRequiredService<RedirectByName>());
        }

        return plan;
    }

    public static void UseRedirectPort(this WebApplication app, Plan? plan)
    {
        if (plan is null)
        {
            return;
        }

        if (plan.Taken)
        {
            if (app.Services.GetService<RedirectByName>() is null)
            {
                app.Logger.LogWarning(
                    "Port {Port} is already in use by another application on this machine, so the redirect to {Product} is not available. Enter the full address instead",
                    plan.Port,
                    Product.Name);
            }

            return;
        }

        app.Use(async (context, next) =>
        {
            if (context.Connection.LocalPort != plan.Port)
            {
                await next(context);
                return;
            }

            var request = context.Request;
            context.Response.Redirect(Target(plan, request.Host.Host, $"{request.PathBase}{request.Path}{request.QueryString}"));
        });
    }

    /// <summary>the console's address under the name the browser used</summary>
    public static string Target(Plan plan, string host, string rest)
    {
        var usualPort = plan.Scheme == "https" ? 443 : 80;
        var port = plan.To == usualPort ? "" : $":{plan.To}";
        return $"{plan.Scheme}://{host}{port}{rest}";
    }

    /// <summary>names to ask for on a shared port 80. The computer's own name, localhost and IPs stay with whoever has the port</summary>
    public static List<string> OwnNames(string? setupName, IEnumerable<string> added, string machine, string domain)
    {
        machine = machine.ToLowerInvariant();
        domain = domain.ToLowerInvariant();
        var names = new List<string?> { setupName };
        if (setupName is { Length: > 0 } && !setupName.Contains('.') && domain.Length > 0)
        {
            names.Add($"{setupName}.{domain}");
        }

        names.AddRange(added);
        string[] left = ["localhost", machine, $"{machine}.{domain}"];
        return
        [
            .. names
                .Select(n => (n ?? "").Trim().TrimEnd('.').ToLowerInvariant())
                .Where(n => ConsoleNames.IsDnsName(n) && !IPAddress.TryParse(n, out _) && !left.Contains(n))
                .Distinct(),
        ];
    }
}
