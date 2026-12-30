using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace RabbidLab.Server;

/// <summary>every request with a session comes through here, and the session ends as soon as something about it isn't right</summary>
public sealed class SessionChecks(
    Accounts accounts,
    Roles roles,
    Sessions sessions,
    SettingsStore settings,
    RiskNotice notices,
    AccountChecks checks,
    ActivityLog log,
    TimeProvider clock)
{
    // the page reports once a minute, so it's always a bit behind
    private static readonly TimeSpan IdleSlack = TimeSpan.FromMinutes(1);

    public async Task Check(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal!;
        var id = Sessions.Current(context.HttpContext);
        if (IsOver(context, principal, id))
        {
            await SignOut(context);
            return;
        }

        // the domain or Windows, every few minutes
        var verdict = await checks.Check(principal, context.HttpContext.RequestAborted);
        if (verdict.Problem is { } problem)
        {
            if (id is not null && sessions.End(id))
            {
                Record(context.HttpContext, principal, "signout.account", "Signed out after an account check", problem);
            }

            await SignOut(context);
            return;
        }

        if (verdict.Groups is { } groups)
        {
            UseGroups(context, principal, groups);
        }
    }

    private static async Task SignOut(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    // idle comes last, it's the only one that writes to the log
    private bool IsOver(CookieValidatePrincipalContext context, ClaimsPrincipal principal, string? id)
    {
        var http = context.HttpContext;
        var who = Who.Of(principal);
        var session = id is null ? null : sessions.Find(id);
        return IsStampOld(principal, who)
            || IsTooOld(context.Properties, who, session)
            || HasNoCode(http, principal)
            || !notices.HasAccepted(who)
            || !roles.CanSignIn(who)
            || PlainHttp.Exposed(http)
            || (id is not null && sessions.IsClosed(id))
            || IsIdle(http, principal, session);
    }

    // it changes with a local password, or when the domain is set up again
    private bool IsStampOld(ClaimsPrincipal principal, Who who)
    {
        var now = who.Source switch
        {
            SignIn.Directory => accounts.Directory?.Stamp,
            SignIn.Windows => SignIn.Windows,
            _ => accounts.Find(who.Username)?.Stamp,
        };
        return principal.FindFirstValue("stamp") is not { } stamp || stamp != now;
    }

    private bool IsTooOld(AuthenticationProperties properties, Who who, Session? session)
    {
        // from before sessions were this short
        if (properties.IsPersistent || properties.ExpiresUtc - properties.IssuedUtc > SignIn.Session)
        {
            return true;
        }

        return who.Source is SignIn.Directory or SignIn.Windows
            && session is not null
            && clock.GetUtcNow() - session.Started > SignIn.Longest;
    }

    private static bool HasNoCode(HttpContext http, ClaimsPrincipal principal)
    {
        var mfa = principal.FindFirstValue("mfa");
        return mfa is null || (mfa == SignIn.Skipped && !SignIn.MaySkipMfa(http));
    }

    // the page signs itself out first, this is for the ones that slept through it
    private bool IsIdle(HttpContext http, ClaimsPrincipal principal, Session? session)
    {
        var minutes = settings.Current.IdleMinutes;
        if (minutes <= 0 || session is null || clock.GetUtcNow() - session.Active <= TimeSpan.FromMinutes(minutes) + IdleSlack)
        {
            return false;
        }

        // two requests at once, and only the first one ends it
        if (sessions.End(session.Id))
        {
            Record(http, principal, "signout.idle", $"Signed out after {SignIn.IdleWords(minutes)} of inactivity");
        }

        return true;
    }

    private static void UseGroups(CookieValidatePrincipalContext context, ClaimsPrincipal principal, IReadOnlyList<string> groups)
    {
        var claims = principal.Claims
            .Where(claim => claim.Type != "group")
            .Select(claim => new Claim(claim.Type, claim.Value))
            .Concat(groups.Select(group => new Claim("group", group)));
        context.ReplacePrincipal(SignedIn.NewPrincipal(claims));
        context.ShouldRenew = true;
    }

    private void Record(HttpContext http, ClaimsPrincipal principal, string action, string title, string? detail = null) =>
        log.Record(principal.Identity?.Name ?? "", ActivityLog.Address(http), "sign-in", action, title, "ok", detail);
}
