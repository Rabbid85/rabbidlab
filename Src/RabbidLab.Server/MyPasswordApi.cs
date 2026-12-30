using System.Security.Claims;

namespace RabbidLab.Server;

public sealed record MyPasswordForm(string? Current, string? Password);

/// <summary>changing your own password, only our local accounts have one here</summary>
public static class MyPasswordApi
{
    public static void MapMyPasswordApi(this WebApplication app) => app.MapPost("/api/me/password", Change);

    private static IResult Change(
        HttpContext context,
        MyPasswordForm form,
        Accounts accounts,
        ActivityLog log,
        SignInLimiter limiter,
        SignInLocks locks)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var username = context.User.Identity?.Name;
        if (username is null || context.User.FindFirstValue("source") != SignIn.Local)
        {
            const string where = "Change Active Directory and Windows passwords in Windows.";
            return Results.BadRequest(new { error = $"Only {Product.Title} local accounts can change their password here. {where}" });
        }

        var from = ActivityLog.Address(context);
        if (!limiter.Take(from))
        {
            return SignInAnswers.TooMany();
        }

        if (accounts.Check(username, form.Current) is null)
        {
            log.Record(context, "access", "account.password.failed", "Entered an incorrect current password", "failed");
            return Results.BadRequest(new { error = "Your current password is incorrect." });
        }

        limiter.GiveBack(from);

        // ends all their sessions, this one too
        if (accounts.SetPassword(username, form.Password) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        locks.ForgetBrowsers(SignInLocks.Key(SignIn.Local, username));
        log.Record(context, "access", "account.password", "Changed their own password");
        return Results.Ok();
    }
}
