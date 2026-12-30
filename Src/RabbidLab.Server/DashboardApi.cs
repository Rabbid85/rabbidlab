namespace RabbidLab.Server;

public sealed record DashboardNoteForm(string? Text);

public sealed record DashboardShownForm(string? Id);

/// <summary>Days is below 0 once it has run out</summary>
public sealed record CertificateRow(string Name, string By, int Days);

public sealed record HelpRow(string Client, string Computer, string? Person, string Text, bool Sent, DateTime At);

/// <summary>what Overview asks for that no other page has</summary>
public static class DashboardApi
{
    private const int MostCertificates = 12;
    private const int MostRequests = 50;
    private const int RequestDays = 30;
    private static readonly TimeSpan LoadsWait = TimeSpan.FromSeconds(3);

    public static void MapDashboardApi(this WebApplication app)
    {
        app.MapGet("/api/me/dashboard", View);
        app.MapPost("/api/me/dashboard", Save);
        app.MapPost("/api/me/dashboard/shown", Choose);
        app.MapPost("/api/me/dashboard/{id}/delete", Delete);
        app.MapPost("/api/me/dashboard/copy", Copy);
        app.MapPost("/api/me/dashboard/note", SaveNote);
        app.MapGet("/api/dashboard/servers", ReadServers);
        app.MapGet("/api/dashboard/requests", ReadRequests);
        app.MapGet("/api/dashboard/certificates", ReadCertificates);
    }

    // --- the dashboards ---
    private static IResult View(HttpContext context, Dashboards dashboards) => Results.Ok(dashboards.For(ViewerOf(context)));

    private static IResult Save(DashboardForm form, HttpContext context, Dashboards dashboards, ActivityLog log) => Change(context, () =>
    {
        var viewer = ViewerOf(context);
        var id = dashboards.Save(viewer, form);
        if (viewer.IsPreview)
        {
            var whose = viewer.IsRole ? $"the dashboard of the role {viewer.Name}" : $"a dashboard of {viewer.Name}";
            log.Record(context, "access", "dashboard.change", $"Changed {whose}");
        }
        return new { id };
    });

    private static IResult Choose(DashboardShownForm form, HttpContext context, Dashboards dashboards) => Change(context, () =>
    {
        dashboards.Choose(ViewerOf(context).Key, form.Id);
        return new { };
    });

    private static IResult Delete(string id, HttpContext context, Dashboards dashboards, ActivityLog log) => Change(context, () =>
    {
        var viewer = ViewerOf(context);
        var name = dashboards.Delete(viewer, id);
        if (viewer.IsPreview)
        {
            log.Record(context, "access", "dashboard.delete", $"Deleted the dashboard {name} of {viewer.Name}");
        }
        return new { };
    });

    // from a preview to the administrator's own dashboard
    private static IResult Copy(DashboardForm form, HttpContext context, Dashboards dashboards) =>
        Change(context, () => dashboards.Copy(SelfOf(context), form));

    private static IResult SaveNote(DashboardNoteForm form, HttpContext context, Dashboards dashboards) => Change(context, () =>
    {
        dashboards.SaveNote(ViewerOf(context).Key, form.Text);
        return new { };
    });

    private static IResult Change(HttpContext context, Func<object> work)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }
        try
        {
            return Results.Ok(work());
        }
        catch (ToolProblem problem)
        {
            return Results.BadRequest(new { error = problem.Message });
        }
    }

    // the person asking, or whom they preview as
    private static DashboardViewer ViewerOf(HttpContext context)
    {
        var who = Who.Of(context.User);
        if (who.As is not { } seen)
        {
            return SelfOf(context);
        }
        var roles = context.RequestServices.GetRequiredService<Roles>();
        return new DashboardViewer(UserKeys.PersonOf(who), roles.NameOf(seen).Name, RolesOf(roles, who), IsPreview: true);
    }

    private static DashboardViewer SelfOf(HttpContext context)
    {
        var who = Who.Self(context.User);
        var name = context.User.FindFirst("name")?.Value;
        return new DashboardViewer(
            UserKeys.PersonOf(who),
            string.IsNullOrEmpty(name) ? who.Username : name,
            RolesOf(context.RequestServices.GetRequiredService<Roles>(), who),
            IsPreview: false);
    }

    private static List<(string Id, string Name)> RolesOf(Roles roles, Who who) => [.. roles.Of(who).Select(role => (role.Id, role.Name))];

    // --- what its parts show ---
    private static async Task<IResult> ReadServers(HttpContext context, Clients clients, ServerLoads loads)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var servers = SeenClients(context, clients)
            .Where(client => client.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();
        await loads.Refresh(servers, LoadsWait);
        return Results.Ok(servers
            .Select(server => (server.Id, Load: loads.Of(server.Id)))
            .Where(reading => reading.Load is not null)
            .ToDictionary(reading => reading.Id, reading => reading.Load));
    }

    private static IEnumerable<Client> SeenClients(HttpContext context, Clients clients) =>
        clients.All().Where(client => client.Approved is not null && DeviceGroups.Sees(context, client));

    // the activity log says which computers have any, or every computer's own file would have to be read
    private static IResult ReadRequests(
        HttpContext context,
        Clients clients,
        DeviceActivity activity,
        ActivityLog log,
        TimeProvider clock)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-RequestDays);
        var asked = log.FindAll(new ActivityFilter(Find: "Help request from", Since: since))
            .Where(entry => entry.Action == "client.help")
            .Select(entry => entry.By)
            .ToHashSet();

        IEnumerable<HelpRow> RequestsOf(Client client) => activity.Read(client.Id, since, now)
            .Where(entry => entry.Kind == DeviceActivity.Help)
            .Select(entry => new HelpRow(
                client.Id,
                client.Computer,
                entry.By,
                entry.Detail ?? entry.Title,
                entry.Tone != "bad",
                entry.At));

        return Results.Ok(clients.All()
            .Where(client => asked.Contains($"The client on {client.Computer}"))
            .Where(client => client.Approved is not null && DeviceGroups.Sees(context, client))
            .SelectMany(RequestsOf)
            .OrderByDescending(request => request.At)
            .Take(MostRequests));
    }

    private static async Task<IResult> ReadCertificates(HttpContext context, Links links, Sensors sensors, TimeProvider clock)
    {
        var seesLinks = Access.Can(context, Permissions.LinksView);
        var seesSensors = Access.Can(context, Permissions.SensorsView);
        if (!seesLinks && !seesSensors)
        {
            return Access.NotAllowed();
        }

        var now = clock.GetUtcNow().UtcDateTime;
        List<(string Name, LinkCert? Certificate)> found = [];
        if (seesLinks)
        {
            // checks the links that are due, which is what reads their certificates
            await links.States(context.RequestAborted, sensors.Has);
            found.AddRange(LinkViews.SeenBy(context, links).Select(link => OfAddress(link.Url, now)));
        }
        if (seesSensors)
        {
            found.AddRange(sensors.All().Where(sensor => sensor.Kind is "web" or "cert").Select(sensor => OfSensor(sensor, now)));
        }

        return Results.Ok(found
            .Where(row => row.Certificate is not null)
            .DistinctBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(row => row.Certificate!.Days)
            .Take(MostCertificates)
            .Select(row => new CertificateRow(row.Name, IssuerOf(row.Certificate!), row.Certificate!.Days)));
    }

    private static (string Name, LinkCert? Certificate) OfAddress(string address, DateTime now)
    {
        var name = Uri.TryCreate(address, UriKind.Absolute, out var url) ? url.Authority : address;
        return (name, SiteCerts.Of(address, now));
    }

    private static (string Name, LinkCert? Certificate) OfSensor(Sensor sensor, DateTime now)
    {
        if (sensor.Kind == "web")
        {
            return OfAddress(sensor.Target, now);
        }
        var port = sensor.Port ?? 443;
        return (port == 443 ? sensor.Target : $"{sensor.Target}:{port}", SiteCerts.Of(sensor.Target, port, now));
    }

    private static string IssuerOf(LinkCert certificate) => certificate.Self ? "Self-signed" : certificate.By ?? "";
}
