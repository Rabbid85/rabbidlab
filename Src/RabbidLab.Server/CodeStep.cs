namespace RabbidLab.Server;

/// <summary>the code from the authenticator app, or setting that app up, right after the password</summary>
public sealed class CodeStep(
    Roles roles,
    ActivityLog log,
    Mfa mfa,
    PendingSignIns pending,
    SignInLocks locks,
    SettingsStore settings,
    SignInSteps steps)
{
    public async Task<IResult> Enter(HttpContext context, MfaSignInForm form)
    {
        // one that waits for the notice is past the code already
        if (pending.Find(form.Ticket) is not { IsNotice: false } waiting)
        {
            return SignInAnswers.TimedOut();
        }

        var ticket = form.Ticket!;
        var entering = waiting.Entering with { Accepted = form.Notice };
        if (locks.IsAnyLocked(context, entering.Keys))
        {
            pending.Remove(ticket);
            return SignInAnswers.Again();
        }

        if (form.Skip)
        {
            return await Skip(context, ticket, entering);
        }

        var secret = pending.Secret(waiting);
        if (waiting.Secret is not null && StopSetup(entering, secret) is { } stopped)
        {
            pending.Remove(ticket);
            return stopped;
        }

        // the password alone must not put somebody else's app on the account
        var isAfterReset = secret is not null && mfa.ResetWaiting(entering.Who);
        if (isAfterReset && CheckReset(context, form, entering) is { } refused)
        {
            return refused;
        }

        var answer = secret is null ? mfa.Check(entering.Who, form.Code) : mfa.Enable(entering.Who, secret, form.Code);
        if (answer == MfaAnswer.Wait)
        {
            return SignInAnswers.TooManyCodes();
        }

        if (answer == MfaAnswer.Wrong)
        {
            return Fail(context, ticket, entering, new WrongCode(MfaApi.WrongCode, "Incorrect MFA code"));
        }

        pending.Remove(ticket);
        if (!roles.CanSignIn(entering.Who))
        {
            return SignInAnswers.Again();
        }

        entering.AddClaim("mfa", "1");
        if (secret is not null)
        {
            var detail = isAfterReset ? "At sign-in, using the one-time code from an MFA reset" : "At sign-in";
            log.Record(entering.Username, ActivityLog.Address(context), "access", "mfa.on", "Enabled MFA", "ok", detail);
        }

        return await steps.Finish(context, entering with { Detail = CompanyDetail(entering) });
    }

    private async Task<IResult> Skip(HttpContext context, string ticket, Entering entering)
    {
        if (!SignIn.MaySkipMfa(context))
        {
            return Access.Forbidden("MFA cannot be skipped.");
        }

        pending.Remove(ticket);
        if (!roles.CanSignIn(entering.Who))
        {
            return SignInAnswers.Again();
        }

        entering.AddClaim("mfa", SignIn.Skipped);
        return await steps.Finish(
            context,
            entering with { Title = "Signed in without MFA", Detail = $"{Product.Name}, using Skip MFA this time" });
    }

    private IResult? StopSetup(Entering entering, string? secret)
    {
        // set up somewhere else since the password, this one doesn't take its place
        if (mfa.Has(entering.Who))
        {
            return SignInAnswers.Again("MFA was just set up for this account. Sign in again.");
        }

        return secret is null ? SignInAnswers.TimedOut() : null;
    }

    private IResult? CheckReset(HttpContext context, MfaSignInForm form, Entering entering) =>
        mfa.CheckReset(entering.Who, form.Reset) switch
        {
            MfaAnswer.Wait => SignInAnswers.TooManyCodes(),
            MfaAnswer.Wrong => Fail(
                context,
                form.Ticket!,
                entering,
                new WrongCode(
                    "The one-time code is incorrect. Ask the administrator who reset your MFA for the code.",
                    "Incorrect one-time code after an MFA reset")),
            _ => null,
        };

    // counts like a wrong password, or a right one would be good for any number of codes
    private IResult Fail(HttpContext context, string ticket, Entering entering, WrongCode wrong)
    {
        var address = ActivityLog.Address(context);
        log.Record(entering.Username, address, "sign-in", "signin.failed", "Sign-in failed", "failed", wrong.Detail);
        if (entering.Keys.Count == 0)
        {
            return SignInAnswers.Wrong(wrong.Error);
        }

        var key = entering.Keys[0];
        var attempt = new WrongTry(key, address, locks.AskerFor(context, key)) { IsKnown = true, Most = settings.Current.LockAfter };
        if (!locks.Wrong(attempt).Just)
        {
            return SignInAnswers.Wrong(wrong.Error);
        }

        pending.Remove(ticket);
        log.Record(
            entering.Username,
            address,
            "sign-in",
            "signin.locked",
            "Locked out",
            "failed",
            "Too many incorrect passwords and codes");
        return Results.Json(
            new { error = SignInAnswers.LockedText(entering.Username), again = true },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    private static string? CompanyDetail(Entering entering)
    {
        if (CompanySignIn.KindOf(entering.Principal) is not { } kind)
        {
            return null;
        }

        var name = CompanySignIn.Name(kind);
        return $"With {name} and the code from the authenticator app: {CompanySignIn.Word(kind)} did not ask for its second step";
    }

    /// <summary>what they read, and what the log says</summary>
    private sealed record WrongCode(string Error, string Detail);
}
