namespace RabbidLab.Server;

public sealed record SignInSettingsForm(int? Idle = null, int? LockAfter = null);

public sealed record UnlockForm(string? Key);

/// <summary>Settings, Sign-in: sign out when idle, how many wrong passwords lock a name, and unlocking one</summary>
public static class SignInSettingsApi
{
    // minutes, 0 is never
    private static readonly int[] IdleChoices = [0, 15, 30, 60, 120, 240, 480];

    public static void MapSignInSettingsApi(this WebApplication app)
    {
        app.MapGet("/api/settings/signin", Read);
        app.MapPost("/api/settings/signin", Save);
        app.MapGet("/api/settings/signin/locks", ReadLocks);
        app.MapPost("/api/settings/signin/locks/unlock", Unlock);
    }

    private static IResult Read(HttpContext context, SettingsStore settings) =>
        Access.Can(context, Permissions.AccessRoles) ? Describe(settings) : Access.NotAllowed();

    private static IResult Save(HttpContext context, SignInSettingsForm form, SettingsStore settings, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
        {
            return refused;
        }

        if (form.Idle is { } idle)
        {
            if (!IdleChoices.Contains(idle))
            {
                return Results.BadRequest(new { error = "Select Never, 15 or 30 minutes, or 1, 2, 4 or 8 hours." });
            }

            settings.Change(all => all.IdleMinutes = idle);
            var title = idle == 0 ? "Disabled Sign out when idle" : $"Set Sign out when idle to {SignIn.IdleWords(idle)}";
            log.Record(context, "admin", "settings.idle", title);
        }

        if (form.LockAfter is { } most)
        {
            if (!SignInLocks.Choices.Contains(most))
            {
                return Results.BadRequest(new { error = "Select 3, 5 or 10 incorrect passwords." });
            }

            settings.Change(all => all.LockAfter = most);
            log.Record(context, "admin", "settings.lock", $"Set the sign-in lockout threshold to {most} incorrect passwords");
        }

        return Describe(settings);
    }

    private static IResult Describe(SettingsStore settings) =>
        Results.Ok(new { idle = settings.Current.IdleMinutes, lockAfter = settings.Current.LockAfter });

    // names that aren't accounts are only counted, they may be passwords in the wrong box
    private static IResult ReadLocks(HttpContext context, SignInLocks locks)
    {
        if (!Access.Can(context, Permissions.AccessUnlock))
        {
            return Access.NotAllowed();
        }

        var (locked, others) = locks.Locked();
        return Results.Ok(new { locked, others });
    }

    private static IResult Unlock(HttpContext context, UnlockForm form, SignInLocks locks, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.AccessUnlock) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var account = locks.Locked().Accounts.FirstOrDefault(account => account.Key == form.Key);
        if (account is null || !locks.Unlock(account.Key))
        {
            return Results.NotFound(new { error = "This username is no longer locked out." });
        }

        log.Record(context, "access", "signin.unlock", $"Unlocked sign-in for {account.Name}", target: account.Name);
        return Results.Ok();
    }
}
