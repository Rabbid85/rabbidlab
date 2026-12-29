namespace RabbidLab.Server;

public static class BannersApi
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(25);

    public static void MapBannersApi(this WebApplication app)
    {
        app.MapGet("/api/banners", Read);
        app.MapPost("/api/banners/acknowledge", Acknowledge);
    }

    private static object View(HttpContext context, Banners banners, Watching watching, Clients clients) => new
    {
        version = banners.Version,
        items = banners.Open().Select(item => new
        {
            item.Id,
            item.At,
            item.Title,
            item.Text,
            item.Tone,
            program = WatchActionsApi.View(item, context, watching, clients),
        }).ToList(),
    };

    // with since it hangs until something changes
    private static async Task<IResult> Read(
        long? since,
        HttpContext context,
        Banners banners,
        Watching watching,
        Clients clients,
        IHostApplicationLifetime life)
    {
        if (!Access.Can(context, Permissions.AlertsBanner))
        {
            return Access.NotAllowed();
        }
        if (since is { } version)
        {
            // every open page has one of these, they held up the server when it had to stop
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, life.ApplicationStopping);
            await banners.Wait(version, LongestWait, stop.Token);
        }
        return Results.Ok(View(context, banners, watching, clients));
    }

    private static IResult Acknowledge(
        BannerAckForm form,
        HttpContext context,
        Banners banners,
        Watching watching,
        Clients clients,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AlertsBanner) is { } refused)
        {
            return refused;
        }

        var titles = banners.Acknowledge(form.Id, ActivityLog.Who(context));
        if (titles.Count == 1)
        {
            log.Record(context, "sensors", "banner.ack", $"Acknowledged the alert banner: {titles[0]}");
        }
        if (titles.Count > 1)
        {
            log.Record(context, "sensors", "banner.ack", $"Acknowledged {titles.Count} alert banners");
        }
        return Results.Ok(View(context, banners, watching, clients));
    }
}
