using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace RabbidLab.Server;

/// <summary>Code only comes along to unlock a locked administrator, Notice is the wording they accepted on the page</summary>
public sealed record SignInForm(
    string? Username,
    string? Password,
    string? Server = null,
    bool Local = false,
    string? Domain = null,
    string? Code = null,
    string? Notice = null);

/// <summary>Reset is the one-time code after somebody reset their MFA</summary>
public sealed record MfaSignInForm(string? Ticket, string? Code, string? Reset = null, bool Skip = false, string? Notice = null);

public sealed record NoticeForm(string? Ticket, bool Accept);

/// <summary>what signin.html asks, all of it is open</summary>
public static class SignInApi
{
    public static void MapSignIn(this WebApplication app)
    {
        app.MapGet("/api/signin", Read);
        app.MapGet("/api/signin/domains", ReadDomains);
        app.MapGet("/api/signin/controllers", ReadControllers);
        app.MapPost("/api/signin", EnterPassword).AddEndpointFilter(SignInLimiter.Filter);
        app.MapPost("/api/signin/mfa", EnterCode);
        app.MapPost("/api/signin/notice", AnswerNotice);
        app.MapPost("/api/signout", SignOut);
        app.MapFirstRunApi();
        app.MapSignInSettingsApi();
        app.MapMyPasswordApi();
    }

    private static IResult Read(
        HttpContext context,
        Accounts accounts,
        Roles roles,
        SettingsStore settings,
        SetupCode setup,
        CompanySignIn company)
    {
        var isSignedIn = context.User.Identity?.IsAuthenticated == true;
        var needsCode = setup.Needed(context);
        return Results.Ok(new
        {
            product = Product.Name,
            version = Product.Version,
            dev = Product.Dev,
            platform = Product.Platform,
            machine = Environment.MachineName,
            setUp = accounts.SetUp,
            domain = accounts.Directory?.Domain,
            server = accounts.Directory?.Server,

            // not before the setup code, a stranger doesn't get to know which domain we're in
            thisDomain = accounts.SetUp || needsCode ? null : ActiveDirectory.ThisDomain(),
            setupCode = needsCode,
            user = isSignedIn ? SignIn.Describe(context.User, roles) : null,
            brand = Brand.Read(settings.Current),
            idle = settings.Current.IdleMinutes,
            plain = PlainHttp.Said(context),
            notice = RiskNotice.Shape(),
            company = accounts.Directory is null ? null : DescribeButton(company.Live),
        });
    }

    private static object? DescribeButton(CompanySetup? live) =>
        live is null ? null : new { kind = live.Kind, word = CompanySignIn.Word(live.Kind) };

    // the short names too, so LAB\name finds lab.contoso.com
    private static async Task<IResult> ReadDomains(Accounts accounts, SignInDomains domains, CancellationToken stop)
    {
        if (accounts.Directory is not { } setUp)
        {
            return Results.NotFound();
        }

        var all = await domains.All(setUp.Domain, stop);
        return Results.Ok(new
        {
            domains = all.Select(domain => domain.Name),
            shortNames = all
                .Where(domain => !string.IsNullOrEmpty(domain.Short))
                .ToDictionary(domain => domain.Name, domain => domain.Short),
        });
    }

    // why is for the warning when none of them answer: a VPN, DNS or no route
    private static async Task<IResult> ReadControllers(
        string? domain,
        Accounts accounts,
        SignInDomains domains,
        IDomainFinder finder,
        CancellationToken stop)
    {
        if (accounts.Directory is not { } setUp)
        {
            return Results.NotFound();
        }

        var wanted = string.IsNullOrWhiteSpace(domain) ? setUp.Domain : SignInDomains.Clean(domain);
        if (!await domains.IsAllowed(wanted, setUp.Domain, stop))
        {
            return Results.BadRequest(new { error = SignInDomains.NotTrusted(wanted, setUp.Domain) });
        }

        var controllers = await finder.Controllers(wanted, stop);
        return Results.Ok(new { controllers, why = await finder.WhyNone(wanted, controllers, stop) });
    }

    private static async Task<IResult> EnterPassword(HttpContext context, SignInForm form, PasswordStep step) =>
        Access.Refuse(context) ?? await step.Check(context, form);

    private static async Task<IResult> EnterCode(HttpContext context, MfaSignInForm form, CodeStep step) =>
        Access.Refuse(context) ?? await step.Enter(context, form);

    // the last step, accepting starts the session and declining starts none
    private static async Task<IResult> AnswerNotice(
        HttpContext context,
        NoticeForm form,
        Roles roles,
        ActivityLog log,
        PendingSignIns pending,
        SignInLocks locks,
        SignInSteps steps)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (pending.Find(form.Ticket) is not { IsNotice: true, Entering: var entering })
        {
            return SignInAnswers.TimedOut();
        }

        pending.Remove(form.Ticket!);
        if (locks.IsAnyLocked(context, entering.Keys) || !roles.CanSignIn(entering.Who))
        {
            return SignInAnswers.Again();
        }

        if (!form.Accept)
        {
            log.Record(
                entering.Username,
                ActivityLog.Address(context),
                "sign-in",
                "notice.declined",
                "Declined the Use at your own risk notice",
                "ok",
                $"Notice version {RiskNotice.Version}. The console was not opened.");
            return Results.Ok(new { declined = true });
        }

        steps.AcceptNotice(context, entering, $"Notice version {RiskNotice.Version}");
        return await steps.Finish(context, entering);
    }

    // idle is the page signing itself out
    private static async Task<IResult> SignOut(HttpContext context, bool? idle, SettingsStore settings, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var minutes = settings.Current.IdleMinutes;
        if (idle == true && context.User.Identity?.IsAuthenticated == true && minutes > 0)
        {
            log.Record(context, "sign-in", "signout.idle", $"Signed out after {SignIn.IdleWords(minutes)} of inactivity");
        }

        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok();
    }
}
