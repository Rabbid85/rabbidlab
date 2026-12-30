using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace RabbidLab.Server;

/// <summary>everything after the right password: the code, the notice, and then a session</summary>
public sealed class SignInSteps(
    Roles roles,
    ActivityLog log,
    SignInLocks locks,
    Mfa mfa,
    PendingSignIns pending,
    RiskNotice notices,
    CompanySignIn company)
{
    /// <summary>everybody needs a code, whoever has no app yet sets one up here</summary>
    public IResult AskForCode(HttpContext context, Entering entering)
    {
        if (mfa.Has(entering.Who))
        {
            var ticket = pending.Add(entering);
            var skip = SignIn.MaySkipMfa(context);
            return entering.Company is { } word
                ? Results.Ok(new { mfa = "code", ticket, skip, company = word })
                : Results.Ok(new { mfa = "code", ticket, skip });
        }

        // or the password alone would be enough to put a new app on the account
        if (mfa.ResetExpired(entering.Who))
        {
            log.Record(
                entering.Username,
                ActivityLog.Address(context),
                "sign-in",
                "signin.refused",
                "Sign-in denied",
                "failed",
                "The MFA reset expired. Reset MFA for this account again.");
            return Access.Forbidden("Your MFA was reset, but the one-time code has expired. Ask an administrator to reset your MFA again.");
        }

        return SetUpMfa(context, entering);
    }

    /// <summary>reset has the page ask for the one-time code too</summary>
    public IResult SetUpMfa(HttpContext context, Entering entering)
    {
        var secret = Totp.NewSecret();
        return Results.Ok(new
        {
            mfa = "setup",
            ticket = pending.Add(entering, secret),
            setup = MfaApi.Setup(entering.Who, secret),
            reset = mfa.ResetWaiting(entering.Who),
            skip = SignIn.MaySkipMfa(context),
            company = entering.Company,
        });
    }

    /// <summary>the end of every sign-in, no session before the notice is accepted</summary>
    public async Task<IResult> Finish(HttpContext context, Entering entering)
    {
        if (!notices.HasAccepted(entering.Who))
        {
            if (entering.Accepted != RiskNotice.Wording)
            {
                return Results.Ok(new { notice = notices.ShapeFor(entering.Who), ticket = pending.Add(entering, isNotice: true) });
            }

            AcceptNotice(context, entering, $"Notice version {RiskNotice.Version}, on the sign-in page");
        }

        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            entering.Principal,
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
        foreach (var key in entering.Keys)
        {
            locks.Right(key, locks.AskerFor(context, key));
        }

        RememberBrowser(context, entering.Keys);
        roles.Seen(entering.Who, entering.Name);
        if (entering.Principal.HasClaim(claim => claim.Type == CompanySignIn.Via))
        {
            company.Used(entering.Username);
        }

        log.Record(entering.Username, ActivityLog.Address(context), "sign-in", "signin", entering.Title, "ok", entering.Detail);
        return Results.Ok(new { user = SignIn.Describe(entering.Principal, roles) });
    }

    public void AcceptNotice(HttpContext context, Entering entering, string detail)
    {
        notices.Accept(entering.Who);
        log.Record(
            entering.Username,
            ActivityLog.Address(context),
            "sign-in",
            "notice.accepted",
            "Accepted the Use at your own risk notice",
            "ok",
            detail);
    }

    // the server itself is never locked out, it has no use for this
    private void RememberBrowser(HttpContext context, IReadOnlyList<string> keys)
    {
        if (keys.Count == 0 || AtServer.Here(context))
        {
            return;
        }

        var options = new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            MaxAge = TimeSpan.FromDays(SignInLocks.BrowserDays),
            IsEssential = true,
        };
        context.Response.Cookies.Append(SignIn.Known, locks.Remember(context.Request.Cookies[SignIn.Known], keys[0]), options);
    }
}
