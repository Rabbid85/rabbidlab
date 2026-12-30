using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>Problem is why GitHub didn't answer, Chosen means somebody clicked Install now</summary>
public sealed record UpdateView(
    string Version,
    string? Available,
    string Status,
    string Message,
    DateTime? CheckedAt,
    bool Automatic,
    long? Downloaded,
    long? Total,
    string? Problem,
    bool CanInstall,
    string Source,
    double? InstallingFor,
    bool Chosen,
    int Sessions = 0);

public sealed record UpdateSettingsForm(bool Automatic);

/// <summary>what every update answer is made from</summary>
public sealed record UpdateParts(UpdateEngine Engine, IUpdateSource Source, IUpdateHost Host, SettingsStore Settings, GitHubOptions GitHub);

public static class UpdateApi
{
    private static readonly TimeSpan LongestHold = TimeSpan.FromSeconds(25);

    // a session whose tab is closed doesn't reload, so it isn't counted
    private static readonly TimeSpan OpenLately = TimeSpan.FromMinutes(2);

    public static void MapUpdateApi(this WebApplication app)
    {
        app.MapGet("/api/update", Read);
        app.MapGet("/api/update/watch", Watch);
        app.MapPost("/api/update/watch/install", InstallFromSignIn);
        app.MapPost("/api/update/settings", ChangeSettings);
        app.MapPost("/api/update/check", Check);
        app.MapPost("/api/update/install", Install);
    }

    /// <summary>with after it's held until something changes, so every open page sees an update start right away</summary>
    private static async Task<IResult> Read(
        string? after,
        bool? opened,
        HttpContext context,
        [AsParameters] UpdateParts parts,
        Sessions sessions,
        TimeProvider clock,
        IHostApplicationLifetime life)
    {
        if (!Access.Can(context, Permissions.UpdatesView))
        {
            return Access.NotAllowed();
        }

        var engine = parts.Engine;
        var nextStep = engine.Stepped;
        engine.Watch(opened == true);
        var status = engine.State.Status;
        var isMoving = status is UpdateStatus.Downloading or UpdateStatus.Installing;
        if (after == Word(status) && !isMoving)
        {
            // a held page must not hold up the stop before an install
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, life.ApplicationStopping);
            try
            {
                await nextStep.WaitAsync(LongestHold, stop.Token);
            }
            catch (Exception e) when (e is TimeoutException or OperationCanceledException)
            {
                // nothing new, the page asks again
            }
        }

        var lately = clock.GetUtcNow() - OpenLately;
        return Results.Ok(View(engine.State, parts) with { Sessions = sessions.All().Count(s => s.LastSeen > lately) });
    }

    /// <summary>for the sign-in page, so it never says why an update failed</summary>
    private static async Task<object> Watch(
        bool? opened,
        bool? wait,
        [AsParameters] UpdateParts parts,
        IHostApplicationLifetime life,
        CancellationToken cancel)
    {
        if (wait != true)
        {
            return PublicView(parts.Engine.Watch(opened == true), parts);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, life.ApplicationStopping);
        return PublicView(await parts.Engine.Watch(opened == true, TimeSpan.FromSeconds(8), stop.Token), parts);
    }

    /// <summary>only what would install by itself anyway, just sooner</summary>
    private static IResult InstallFromSignIn(HttpContext context, [AsParameters] UpdateParts parts, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (!CanInstallFromSignIn(parts.Engine.State, parts))
        {
            return Access.Forbidden("Sign in to install the update.");
        }

        return Results.Ok(PublicView(StartInstall(context, parts.Engine, log, "Install update from the sign-in page"), parts));
    }

    private static async Task<IResult> ChangeSettings(
        UpdateSettingsForm form,
        HttpContext context,
        [AsParameters] UpdateParts parts,
        ActivityLog log,
        CancellationToken cancel)
    {
        if (Access.RefuseUnless(context, Permissions.UpdatesAuto) is { } refused)
        {
            return refused;
        }

        parts.Settings.Change(s => s.AutomaticUpdates = form.Automatic);
        log.Record(context, "admin", "update.settings", form.Automatic ? "Enabled automatic updates" : "Disabled automatic updates");
        return Results.Ok(View(await parts.Engine.TryNow(cancel), parts));
    }

    private static async Task<IResult> Check(HttpContext context, [AsParameters] UpdateParts parts, CancellationToken cancel)
    {
        if (Access.RefuseUnless(context, Permissions.UpdatesCheck) is { } refused)
        {
            return refused;
        }

        return Results.Ok(View(await parts.Engine.CheckNow(cancel), parts));
    }

    private static IResult Install(HttpContext context, [AsParameters] UpdateParts parts, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.UpdatesInstall) is { } refused)
        {
            return refused;
        }

        if (!parts.Host.CanInstall)
        {
            var error = "In Docker, update by downloading the new release from GitHub and running docker compose up -d --build. Your data is preserved.";
            return Results.BadRequest(new { error });
        }

        return Results.Ok(View(StartInstall(context, parts.Engine, log, "Install update"), parts));
    }

    /// <summary>answers right away, the activity log gets how it went later</summary>
    private static UpdateState StartInstall(HttpContext context, UpdateEngine engine, ActivityLog log, string title)
    {
        var by = ActivityLog.Who(context);
        var address = ActivityLog.Address(context);
        return engine.InstallNow(done =>
        {
            var isInstalling = done.Status == UpdateStatus.Installing;
            var what = $"{title}: {Product.Software} {done.Available ?? done.Version}";
            log.Record(
                by,
                address,
                "admin",
                "update.install",
                what,
                isInstalling ? "ok" : "failed",
                isInstalling ? null : done.Message,
                target: ActivityEntry.ThisServer);
        });
    }

    private static string Word(UpdateStatus status) => status.ToString().ToLowerInvariant();

    private static UpdateView View(UpdateState state, UpdateParts parts) => new(
        state.Version,
        state.Available,
        Word(state.Status),
        state.Message,
        parts.Source.CheckedAt,
        parts.Settings.Current.AutomaticUpdates,
        state.Downloaded,
        state.Total,
        parts.Source.Problem,
        parts.Host.CanInstall,
        parts.GitHub.Manifest,
        parts.Engine.InstallingFor?.TotalSeconds,
        parts.Engine.Chosen);

    // nobody has to be signed in to read this
    private static object PublicView(UpdateState state, UpdateParts parts) => new
    {
        version = state.Version,
        available = state.Available,
        status = Word(state.Status),
        downloaded = state.Downloaded,
        total = state.Total,
        checking = parts.Engine.Checking,
        checkedAt = parts.Source.CheckedAt,
        canInstall = parts.Host.CanInstall,
        installHere = CanInstallFromSignIn(state, parts),
        installingFor = parts.Engine.InstallingFor?.TotalSeconds,
    };

    // never while somebody signed in is working
    private static bool CanInstallFromSignIn(UpdateState state, UpdateParts parts) =>
        parts.Host.CanInstall && parts.Host.Automatic && state.Status == UpdateStatus.Available && !parts.Engine.InUseNow;
}
