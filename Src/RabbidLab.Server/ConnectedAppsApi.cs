namespace RabbidLab.Server;

public sealed record AppKeysForm(List<string>? Keys);

public sealed record AppMatchForm(string? Match, bool? Create);

public sealed record AppPickForm(string? Account, string? User);

public sealed record AppKeepForm(string? Rule, string? App, string? Group, string? Account);

/// <summary>the Connected apps page. whatever changes an app or keeps a secret also asks who you are</summary>
public static class ConnectedAppsApi
{
    private const string Area = "apps";

    public static void AddConnectedApps(this IServiceCollection services)
    {
        services.AddSingleton<AppHttp>();
        services.AddSingleton<IAppConnector, ScimConnector>();
        services.AddSingleton<IAppConnector, GoogleConnector>();
        services.AddSingleton<IAppConnector, ScriptConnector>();
        services.AddSingleton<ConnectedApps>();
        services.AddHostedService<ConnectedAppsWorker>();
    }

    public static void MapConnectedAppsApi(this WebApplication app)
    {
        app.MapGet("/api/apps", View);
        app.MapPost("/api/apps", Connect);
        app.MapPost("/api/apps/{id}/sync", Sync);
        app.MapPost("/api/apps/{id}/settings", SetMatching);
        app.MapPost("/api/apps/{id}/pause", Pause);
        app.MapPost("/api/apps/{id}/pick", Pick);
        app.MapPost("/api/apps/{id}/delete", Remove);
        app.MapPost("/api/apps/rules", SaveRule);
        app.MapPost("/api/apps/rules/preview", PreviewRule);
        app.MapPost("/api/apps/rules/{id}/delete", DeleteRule);
        app.MapPost("/api/apps/keep", Keep);
        app.MapPost("/api/apps/apply", Apply);
    }

    private static async Task<IResult> View(HttpContext context, ConnectedApps apps)
    {
        if (!Access.Can(context, Permissions.AppsView))
        {
            return Access.NotAllowed();
        }

        var now = await apps.Look(context.RequestAborted);
        return Results.Ok(ConnectedAppsView.Of(now, apps, Access.Can(context, Permissions.AppsManage)));
    }

    private static Task<IResult> Connect(ConnectedAppForm form, HttpContext context, ConnectedApps apps, ActivityLog log) =>
        ChangeConfirmed(context, async () =>
        {
            var isNew = string.IsNullOrEmpty(form.Id);
            var app = await apps.Connect(form, ActivityLog.Who(context), context.RequestAborted);
            var accounts = PlainText.Count(app.Accounts.Count, "account", "accounts");
            var groups = PlainText.Count(app.Groups.Count, "group", "groups");
            log.Record(
                context,
                Area,
                isNew ? "apps.connect" : "apps.edit",
                $"{(isNew ? "Connected" : "Changed the connection to")} {app.Name}",
                detail: $"{accounts} and {groups} read.",
                target: app.Name);
            return Results.Ok(new { id = app.Id });
        });

    private static Task<IResult> Sync(string id, HttpContext context, ConnectedApps apps) => Change(context, async () =>
    {
        var ok = await apps.Sync(id, ActivityLog.Who(context), context.RequestAborted);
        return apps.Read().Apps.Find(app => app.Id == id) is { } synced
            ? Results.Ok(new { ok, problem = synced.Problem })
            : Results.NotFound(new { error = "This app is no longer connected." });
    });

    private static Task<IResult> SetMatching(string id, AppMatchForm form, HttpContext context, ConnectedApps apps, ActivityLog log) =>
        Change(context, () =>
        {
            if (form.Match is not null && !ConnectedApps.MatchWays.Contains(form.Match))
            {
                throw new AppProblem("Select how accounts are matched.");
            }

            var name = apps.SetMatching(id, form.Match, form.Create);
            var detail = form.Create == true ? "Accounts are made." : "Accounts are not made.";
            if (form.Match is not null)
            {
                detail = $"Accounts are matched by {form.Match}.";
            }

            log.Record(context, Area, "apps.settings", $"Changed settings for {name}", detail: detail, target: name);
            return Done();
        });

    private static Task<IResult> Pause(string id, OnForm form, HttpContext context, ConnectedApps apps, ActivityLog log) =>
        Change(context, () =>
        {
            var name = apps.Pause(id, form.On);
            log.Record(context, Area, "apps.pause", $"{(form.On ? "Paused" : "Resumed")} sync for {name}", target: name);
            return Done();
        });

    private static Task<IResult> Pick(string id, AppPickForm form, HttpContext context, ConnectedApps apps) => Change(context, () =>
    {
        apps.Pick(id, form.Account ?? "", form.User, ActivityLog.Who(context));
        return Done();
    });

    private static Task<IResult> Remove(string id, HttpContext context, ConnectedApps apps, ActivityLog log) =>
        ChangeConfirmed(context, () =>
        {
            if (apps.Remove(id) is { } gone)
            {
                const string Detail = "Nothing was changed in the app. Its saved secret was deleted.";
                log.Record(context, Area, "apps.remove", $"Removed the connection to {gone.Name}", detail: Detail, target: gone.Name);
            }

            return Done();
        });

    private static Task<IResult> PreviewRule(AccessRuleForm form, HttpContext context, ConnectedApps apps) =>
        Change(context, async () => Results.Ok(new { plan = await apps.Preview(form, context.RequestAborted) }));

    // an automatic rule gives what it owes right away
    private static Task<IResult> SaveRule(
        AccessRuleForm form,
        HttpContext context,
        ConnectedApps apps,
        ActivityLog log,
        IHostApplicationLifetime server) => ChangeConfirmed(context, async () =>
    {
        var by = ActivityLog.Who(context);
        var rule = apps.SaveRule(form, by);
        var isAutomatic = rule.Mode == AccessRule.Automatic;
        var gives = PlainText.Count(rule.To.Count, "group or role", "groups and roles");
        var detail = $"{gives}, given {(isAutomatic ? "automatically" : "after approval")}.";
        log.Record(context, Area, "apps.rule", $"Saved the access rule for {rule.AdName}", detail: detail, target: rule.AdName);

        var (done, failed) = (0, 0);
        if (isAutomatic)
        {
            (done, failed) = await apps.ApplyRule(rule.Id, by, server.ApplicationStopping);
        }

        return Results.Ok(new { id = rule.Id, done, failed });
    });

    private static Task<IResult> DeleteRule(string id, HttpContext context, ConnectedApps apps, ActivityLog log) =>
        Change(context, () =>
        {
            if (apps.DeleteRule(id) is { } gone)
            {
                const string Detail = "Nobody lost access. The groups and roles no longer follow the Active Directory group.";
                log.Record(
                    context,
                    Area,
                    "apps.rule.delete",
                    $"Deleted the access rule for {gone.AdName}",
                    detail: Detail,
                    target: gone.AdName);
            }

            return Done();
        });

    private static Task<IResult> Keep(AppKeepForm form, HttpContext context, ConnectedApps apps) => Change(context, () =>
    {
        apps.Keep(form.Rule ?? "", form.App ?? "", form.Group ?? "", form.Account ?? "");
        return Done();
    });

    private static Task<IResult> Apply(
        AppKeysForm form,
        HttpContext context,
        ConnectedApps apps,
        ActivityLog log,
        IHostApplicationLifetime server) => ChangeConfirmed(context, async () =>
    {
        // somebody who closes the page still wants the rest done
        var (done, failed) = await apps.Apply(form.Keys ?? [], ActivityLog.Who(context), server.ApplicationStopping);
        log.Record(
            context,
            Area,
            "apps.apply",
            $"Applied {PlainText.Count(done, "change", "changes")} in connected apps",
            failed > 0 ? "warning" : "ok",
            failed > 0 ? $"{failed} failed. Each app's Activity says why." : null);
        return Results.Ok(new { done, failed });
    });

    private static Task<IResult> Done() => Task.FromResult(Results.Ok(new { }));

    private static async Task<IResult> ChangeConfirmed(HttpContext context, Func<Task<IResult>> change)
    {
        // no access comes first, nobody should type a password for nothing
        var refused = Access.RefuseUnless(context, Permissions.AppsManage)
            ?? context.RequestServices.GetRequiredService<Confirmations>().Refuse(context);
        return refused ?? await Try(change);
    }

    private static async Task<IResult> Change(HttpContext context, Func<Task<IResult>> change) =>
        Access.RefuseUnless(context, Permissions.AppsManage) ?? await Try(change);

    private static async Task<IResult> Try(Func<Task<IResult>> change)
    {
        try
        {
            return await change();
        }
        catch (Exception problem) when (AppProblem.IsFault(problem))
        {
            var error = problem switch
            {
                AppProblem => problem.Message,
                OperationCanceledException => "The app did not answer in time.",
                _ => $"The app could not be reached: {problem.Message}",
            };
            return Results.BadRequest(new { error });
        }
    }
}
