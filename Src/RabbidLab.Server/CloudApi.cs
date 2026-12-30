namespace RabbidLab.Server;

/// <summary>the two IDs the script prints</summary>
public sealed record ManualCloud(string? Tenant, string? App);

/// <summary>connecting and disconnecting Microsoft cloud, the lists are in CloudLists</summary>
public static class CloudApi
{
    private const string AlreadyConnected = "Microsoft cloud is already connected. Disconnect it first.";

    public static void MapCloudApi(this WebApplication app)
    {
        app.MapGet("/api/cloud", State);
        app.MapPost("/api/cloud/connect", Connect);
        app.MapPost("/api/cloud/cancel", Cancel);
        app.MapPost("/api/cloud/manual/script", Script);
        app.MapPost("/api/cloud/manual", ConnectManual);
        app.MapPost("/api/cloud/disconnect", Disconnect);
        app.MapCloudLists();
    }

    private static IResult State(HttpContext context, MicrosoftCloud cloud)
    {
        if (!Access.Can(context, Permissions.CloudView) && !Access.Can(context, Permissions.CloudConnect))
        {
            return Access.NotAllowed();
        }

        // finished is read first, or a connect ending right now shows as done but not connected
        var connecting = cloud.Connecting;
        var isFinished = connecting?.Finished ?? true;
        var connection = cloud.Now();

        // one made by hand is saved before Exchange and Azure were looked at
        var connected = cloud.Connected && isFinished;
        return Results.Ok(new
        {
            connected,
            tenant = connection.TenantName,
            domain = connection.Domain,
            tenantId = connection.Tenant,
            app = connection.AppId,
            since = connection.Connected,
            by = connection.ConnectedBy,
            exchange = connection.Exchange,
            subscriptions = connection.Subscriptions.Count,
            notes = connection.Notes,
            manual = connection.Manual,
            permissions = connected ? MicrosoftCloud.Granted(connection) : MicrosoftCloud.GraphPermissions,
            role = connected ? MicrosoftCloud.RoleOf(connection) : MicrosoftCloud.RoleName,
            here = AtServer.Here(context),
            computer = Environment.MachineName,
            connecting = connecting is null ? null : ToView(context, connecting, isFinished),
        });
    }

    private static object ToView(HttpContext context, CloudConnecting connecting, bool isFinished)
    {
        // whoever has the address can finish the sign-in, so only the one who started it gets it
        var isMine = Access.Can(context, Permissions.CloudConnect) && connecting.By == ActivityLog.Who(context);
        return new
        {
            url = isMine ? connecting.Url : "",
            expires = connecting.Expires,
            by = connecting.By,
            manual = connecting.Manual,
            step = connecting.Step,
            at = connecting.At,
            of = connecting.Of,
            done = connecting.Done(),
            problem = connecting.Problem,
            finished = isFinished,
        };
    }

    private static IResult Connect(HttpContext context, MicrosoftCloud cloud, Confirmations confirm, ActivityLog log)
    {
        if (Refuse(context, confirm) is { } refused)
        {
            return refused;
        }

        if (cloud.Connected)
        {
            return Bad(AlreadyConnected);
        }

        // Microsoft sends the browser back to http://localhost, so it has to be a browser on this computer
        if (!AtServer.Here(context))
        {
            var error = $"Microsoft's sign-in comes back to the computer the browser is on. Open Rabbid Lab in a browser on {Environment.MachineName} to connect, or set it up manually from here.";
            return Results.Json(new { error, away = true }, statusCode: StatusCodes.Status409Conflict);
        }

        var who = ActivityLog.Who(context);
        if (cloud.Active is { } active && active.By != who)
        {
            return Busy($"{active.By} is connecting Microsoft cloud now.");
        }

        var connecting = cloud.Connect(who);
        if (connecting.By != who || connecting.Manual)
        {
            return Busy("Microsoft cloud is being connected already.");
        }

        log.Record(context, "cloud", "cloud.connect", "Started connecting Microsoft cloud");
        return Results.Ok(new { url = connecting.Url, expires = connecting.Expires });
    }

    private static IResult Cancel(HttpContext context, MicrosoftCloud cloud, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.CloudConnect) is { } refused)
        {
            return refused;
        }

        var cancelled = cloud.Cancel();
        if (cancelled)
        {
            log.Record(context, "cloud", "cloud.connect", "Cancelled connecting Microsoft cloud");
        }

        return Results.Ok(new { cancelled });
    }

    private static IResult Script(HttpContext context, MicrosoftCloud cloud)
    {
        if (Access.RefuseUnless(context, Permissions.CloudConnect) is { } refused)
        {
            return refused;
        }

        if (cloud.Connected)
        {
            return Bad(AlreadyConnected);
        }

        return Results.Ok(new
        {
            script = cloud.Script(),
            name = MicrosoftCloud.AppName,
            role = MicrosoftCloud.RoleName,
            permissions = MicrosoftCloud.GraphPermissions,
        });
    }

    private static IResult ConnectManual(
        ManualCloud form,
        HttpContext context,
        MicrosoftCloud cloud,
        Confirmations confirm,
        ActivityLog log)
    {
        if (Refuse(context, confirm) is { } refused)
        {
            return refused;
        }

        if (cloud.Connected)
        {
            return Bad(AlreadyConnected);
        }

        if (!Guid.TryParse(form.Tenant?.Trim(), out var tenant) || !Guid.TryParse(form.App?.Trim(), out var made))
        {
            return Bad("Enter the Tenant ID and the App ID the script printed. Each is 32 letters and digits in five groups.");
        }

        try
        {
            cloud.ConnectManual(ActivityLog.Who(context), tenant.ToString(), made.ToString());
        }
        catch (CloudProblem e)
        {
            return Bad(e.Message);
        }

        log.Record(context, "cloud", "cloud.connect", $"Started connecting Microsoft cloud with an app registration made by hand ({made})");
        return Results.Ok(new { started = true });
    }

    private static async Task<IResult> Disconnect(HttpContext context, MicrosoftCloud cloud, Confirmations confirm, ActivityLog log)
    {
        if (Refuse(context, confirm) is { } refused)
        {
            return refused;
        }

        var tenant = cloud.Now().TenantName;
        var problem = await cloud.Disconnect();
        log.Record(context, "cloud", "cloud.disconnect", $"Disconnected Microsoft cloud ({tenant})", problem is null ? "ok" : "warn");
        return Results.Ok(new { problem });
    }

    private static IResult? Refuse(HttpContext context, Confirmations confirm) =>
        Access.RefuseUnless(context, Permissions.CloudConnect) ?? confirm.Refuse(context);

    private static IResult Bad(string error) => Results.BadRequest(new { error });

    private static IResult Busy(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status409Conflict);
}
