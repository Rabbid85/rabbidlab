namespace RabbidLab.Server;

/// <summary>what a computer started from the boot media asks for, with no sign-in</summary>
public static class BootStartApi
{
    public static void MapBootStartApi(this WebApplication app)
    {
        app.MapPost($"{BootApi.Start}/hello", Hello);
        app.MapPost($"{BootApi.Start}/still", Still);
        app.MapGet($"{BootApi.Start}/media/{{ticket}}", DownloadIso);
    }

    private static IResult Hello(
        HelloForm form,
        HttpContext context,
        NewComputers waiting,
        Installs installs,
        HelloLimiter limiter,
        ActivityLog log)
    {
        var address = ActivityLog.Address(context);
        if (!limiter.Take(address))
        {
            return TooMany("Too many tries from this address. Wait a few minutes.");
        }
        if (waiting.Hello(form, Addresses.Normal(address) ?? address) is not { } computer)
        {
            return TooMany("Too many computers are waiting. Remove some under Imaging, New computers.");
        }

        computer.Problem = installs.StartedAgain(computer.Serial, computer.Mac);
        var title = $"{BootApi.Words(computer)} started from the boot media and is waiting";
        log.Record("Boot media", address, "clients", "boot.hello", title, "ok", computer.Problem);
        return Results.Ok(new { id = computer.Id, secret = computer.Secret });
    }

    private static IResult TooMany(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status429TooManyRequests);

    // every few seconds. Once it's approved it gets a token, a new one each time until the install starts
    private static IResult Still(StillForm form, NewComputers waiting, Installs installs)
    {
        if (waiting.Still(form) is not { } state)
        {
            return Results.NotFound();
        }

        var install = state == NewComputers.Waiting ? waiting.Find(form.Id)?.Install : null;
        return install is not null && installs.Renew(install) is { } token
            ? Results.Ok(new { state = "install", token })
            : Results.Ok(new { state });
    }

    // for a computer making a USB drive, the ticket is from its job
    private static IResult DownloadIso(string ticket, BootMedia media)
    {
        return media.Admits(ticket) && File.Exists(media.Iso)
            ? Results.File(media.Iso, "application/octet-stream", enableRangeProcessing: true)
            : Results.NotFound();
    }
}
