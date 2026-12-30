namespace RabbidLab.Server;

public sealed record CodeForm(string? Code);

public sealed record MfaResetForm(string? Source, string? Username);

/// <summary>Settings, Account: setting up your own app and taking it off. Reset is for somebody whose phone is gone</summary>
public static class MfaApi
{
    public const string WrongCode =
        "The code is incorrect. Codes change every 30 seconds. Enter the code your authenticator app shows now.";

    public const string TooMany = "Too many incorrect codes. Wait a few minutes, then try again.";

    private const string AlreadyOn =
        "MFA is already enabled. Disable it with a code from your authenticator app, then set it up again.";

    public static void MapMfaApi(this WebApplication app)
    {
        app.MapGet("/api/mfa", Read);
        app.MapPost("/api/mfa/setup", Begin);
        app.MapPost("/api/mfa/on", TurnOn);
        app.MapPost("/api/mfa/off", TurnOff);
        app.MapPost("/api/mfa/reset", Reset);
    }

    /// <summary>everything the page shows for a new secret. Dev has its own name in the app, so the two don't get mixed up</summary>
    public static object Setup(Who who, string secret) => new
    {
        secret,
        account = who.Username,
        qr = QrPicture.Of(Totp.Uri(Product.Name, who.Username, secret)),
    };

    // admins is for the hint that one administrator with one phone isn't enough
    private static IResult Read(HttpContext context, Mfa mfa, Roles roles)
    {
        var who = Who.Of(context.User);
        int? admins = Access.Can(context, Permissions.AccessRoles) ? CountAdmins(mfa, roles) : null;
        return Results.Ok(new { since = mfa.Since(who.Source, who.Username), admins });
    }

    private static int CountAdmins(Mfa mfa, Roles roles) =>
        roles.Snapshot().People.Count(person => mfa.Since(person.Source, person.Username) is not null && roles.IsAdmin(UserOf(person)));

    // only while it's off, or a new app would take the old one's place without a code from it
    private static IResult Begin(HttpContext context, Mfa mfa)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var who = Who.Of(context.User);
        return mfa.Has(who) ? Results.BadRequest(new { error = AlreadyOn }) : Results.Ok(Setup(who, mfa.Begin(who)));
    }

    private static IResult TurnOn(CodeForm form, HttpContext context, Mfa mfa, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var who = Who.Of(context.User);
        if (mfa.Has(who))
        {
            return Results.BadRequest(new { error = AlreadyOn });
        }

        switch (mfa.Confirm(who, form.Code))
        {
            case null:
                return SignInAnswers.Again("MFA setup took too long. Scan the new QR code and try again.");
            case MfaAnswer.Wait:
                return SignInAnswers.TooManyCodes();
            case MfaAnswer.Wrong:
                return Results.BadRequest(new { error = WrongCode });
            default:
                log.Record(context, "access", "mfa.on", "Enabled MFA");
                return Results.Ok();
        }
    }

    // takes a code, so somebody at a browser left open can't do it
    private static IResult TurnOff(CodeForm form, HttpContext context, Mfa mfa, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var who = Who.Of(context.User);
        switch (mfa.Check(who, form.Code))
        {
            case MfaAnswer.Wait:
                return SignInAnswers.TooManyCodes();
            case MfaAnswer.Wrong:
                log.Record(context, "access", "mfa.off.failed", "Entered an incorrect MFA code", "failed");
                return Results.BadRequest(new { error = WrongCode });
            default:
                mfa.Remove(who.Source, who.Username);
                log.Record(context, "access", "mfa.off", "Disabled MFA");
                return Results.Ok();
        }
    }

    // the answer has the one-time code, whoever reset it passes that on
    private static IResult Reset(
        MfaResetForm form,
        HttpContext context,
        Mfa mfa,
        Roles roles,
        Confirmations confirm,
        ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.AccessMfa) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var person = FindPerson(form, roles);
        if (person is null || !HasOrHad(mfa, person))
        {
            return Results.BadRequest(new { error = "MFA is not set up for this account." });
        }

        var me = Who.Of(context.User);
        if (person.Source == me.Source && string.Equals(person.Username, me.Username, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new
            {
                error = "To reset your own MFA, disable it in Settings > Account with a code from your authenticator app.",
            });
        }

        // together with their password that would be somebody's way up
        var above = roles.Outranking(me).Select(role => role.Id).ToHashSet();
        if (roles.Of(UserOf(person)).FirstOrDefault(role => above.Contains(role.Id)) is { } higher)
        {
            return Access.Forbidden(
                $"{person.Username} has the {higher.Name} role. Only someone in a higher tier than {higher.Name} can reset their MFA.");
        }

        var code = mfa.Reset(person.Source, person.Username);
        log.Record(
            context,
            "access",
            "mfa.reset",
            $"Reset MFA for {person.Username}",
            "ok",
            "Issued a one-time code to set up MFA again");
        return Results.Ok(new { code, hours = (int) Mfa.ResetLife.TotalHours });
    }

    private static Person? FindPerson(MfaResetForm form, Roles roles) =>
        roles.Snapshot().People.FirstOrDefault(person =>
            person.Source == form.Source && string.Equals(person.Username, form.Username, StringComparison.OrdinalIgnoreCase));

    // a reset that ran out can be given again
    private static bool HasOrHad(Mfa mfa, Person person) =>
        mfa.Since(person.Source, person.Username) is not null || mfa.ResetWaiting(person.Source, person.Username);

    private static Who UserOf(Person person) => new(person.Source, person.Username, person.Domain, person.Groups);
}
