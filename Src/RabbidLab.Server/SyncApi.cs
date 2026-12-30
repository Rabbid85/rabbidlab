namespace RabbidLab.Server;

/// <summary>What is all, dcs or m365, and Full is an Initial sync of Entra Connect</summary>
public sealed record SyncForm(string? What, bool Full);

/// <summary>the Sync page</summary>
public static class SyncApi
{
    public static void AddSync(this IServiceCollection services)
    {
        services.AddSingleton<IReplicator>(_ => OperatingSystem.IsWindows() ? new WindowsReplicator() : new NoReplicator());
        services.AddSingleton<SyncEngine>();
    }

    public static void MapSyncApi(this WebApplication app)
    {
        app.MapGet("/api/sync", (bool? fresh, HttpContext context, SyncEngine sync) => UsersApi.Try(
            context,
            Permissions.AdView,
            async () => Results.Ok(await sync.View(fresh == true, context.RequestAborted)),
            change: false,
            whole: true));

        // it runs on by itself, the page asks how far it is
        app.MapPost("/api/sync", (SyncForm form, HttpContext context, SyncEngine sync) => UsersApi.Try(
            context,
            Permissions.AdChange,
            async () => sync.Start(form.What ?? "", form.Full, ActivityLog.Who(context), ActivityLog.Address(context)) is { } problem
                ? Results.Json(new { error = problem }, statusCode: StatusCodes.Status409Conflict)
                : Results.Ok(await sync.View(false, context.RequestAborted)),
            whole: true));
    }
}
