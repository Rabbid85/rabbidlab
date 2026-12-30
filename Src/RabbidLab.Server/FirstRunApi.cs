namespace RabbidLab.Server;

public sealed record LocalSetupForm(string? Username, string? Password);

public sealed record DirectorySetupForm(string? Domain, string? Username, string? Password, string? Server = null);

/// <summary>the first visit, whoever sets us up becomes the administrator. From another computer it takes the setup code</summary>
public static class FirstRunApi
{
    public static void MapFirstRunApi(this WebApplication app)
    {
        app.MapPost("/api/setup/code", CheckCode);
        app.MapPost("/api/setup/local", SetUpLocal);
        app.MapGet("/api/setup/directory/domains", ReadDomains);
        app.MapGet("/api/setup/directory/controllers", ReadControllers);
        app.MapPost("/api/setup/directory", SetUpDirectory).AddEndpointFilter(SignInLimiter.Filter);
    }

    private static IResult CheckCode(HttpContext context, Accounts accounts, SetupCode code)
    {
        if ((Access.Refuse(context) ?? code.Refuse(context)) is { } refused)
        {
            return refused;
        }

        return accounts.SetUp
            ? SignInAnswers.AlreadySetUp()
            : Results.Ok(new { ok = true, thisDomain = ActiveDirectory.ThisDomain() });
    }

    private static IResult SetUpLocal(
        HttpContext context,
        LocalSetupForm form,
        Accounts accounts,
        Roles roles,
        ActivityLog log,
        SetupCode code,
        SignInSteps steps)
    {
        if ((Access.Refuse(context) ?? code.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var (account, problem) = accounts.SetUpLocal(form.Username, form.Password);
        if (account is null)
        {
            return accounts.SetUp ? Results.Conflict(new { error = problem }) : Results.BadRequest(new { error = problem });
        }

        code.Done();
        roles.SetUp(new Member { Kind = Member.Local, Name = account.Username }, null);
        log.Record(
            account.Username,
            ActivityLog.Address(context),
            "sign-in",
            "setup.local",
            $"Set up {Product.Title} with a local account",
            "ok");

        var signedIn = new SignedIn(SignIn.Local, account.Username, account.Username, account.Stamp);
        return steps.SetUpMfa(context, new Entering(signedIn.ToPrincipal(), account.Username, []));
    }

    private static async Task<IResult> ReadDomains(
        HttpContext context,
        Accounts accounts,
        IDomainFinder finder,
        SetupCode code,
        CancellationToken stop)
    {
        if (accounts.SetUp)
        {
            return Results.NotFound();
        }

        return code.Refuse(context)
            ?? Results.Ok(new { domains = await finder.Domains(stop), thisDomain = ActiveDirectory.ThisDomain() });
    }

    private static async Task<IResult> ReadControllers(
        string? domain,
        HttpContext context,
        Accounts accounts,
        IDomainFinder finder,
        SetupCode code,
        CancellationToken stop)
    {
        if (accounts.SetUp)
        {
            return Results.NotFound();
        }

        if (code.Refuse(context) is { } refused)
        {
            return refused;
        }

        return SignInDomains.Problem(domain) is { } problem
            ? Results.BadRequest(new { error = problem })
            : Results.Ok(new { controllers = await finder.Controllers(SignInDomains.Clean(domain), stop) });
    }

    private static async Task<IResult> SetUpDirectory(
        HttpContext context,
        DirectorySetupForm form,
        Accounts accounts,
        Roles roles,
        ActivityLog log,
        IDirectory directory,
        IDomainFinder finder,
        SetupCode code,
        SignInSteps steps)
    {
        if ((Access.Refuse(context) ?? code.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (accounts.SetUp)
        {
            return SignInAnswers.AlreadySetUp();
        }

        if (ProblemIn(form) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var domain = SignInDomains.Clean(form.Domain);
        var server = PlainText.Trimmed(form.Server)?.ToLowerInvariant();
        DirectoryUser? user;
        string host;
        try
        {
            host = await finder.Host(domain, server, context.RequestAborted);
            user = await directory.SignIn(domain, host, [], form.Username!, form.Password!, context.RequestAborted);
        }
        catch (DirectoryProblem e)
        {
            return Results.BadRequest(new { error = e.Message });
        }

        if (user is null)
        {
            return SignInAnswers.Wrong("The username or password is incorrect.");
        }

        // somebody else was faster
        if (accounts.SetUpDirectory(domain, server) is { } taken)
        {
            return Results.Conflict(new { error = taken });
        }

        code.Done();
        log.Record(
            user.Username,
            ActivityLog.Address(context),
            "sign-in",
            "setup.directory",
            $"Set up {Product.Title} with Active Directory "
                + $"({domain}, domain controller: {server ?? "Automatic"}, all domain users have the User role)",
            "ok");
        roles.SetUp(
            new Member { Kind = Member.Person, Name = user.Username, Display = user.Name },
            new Member { Kind = Member.Everyone, Name = "ad" });

        var signedIn = new SignedIn(SignIn.Directory, user.Username, user.Name, accounts.Directory!.Stamp)
        {
            Domain = domain,
            Server = host,
            Groups = user.Groups,
            PasswordSet = user.PasswordSet,
        };
        return steps.SetUpMfa(context, new Entering(signedIn.ToPrincipal(), user.Name, []));
    }

    private static string? ProblemIn(DirectorySetupForm form)
    {
        if ((SignInDomains.Problem(form.Domain) ?? SignInDomains.ServerProblem(form.Server)) is { } problem)
        {
            return problem;
        }

        return string.IsNullOrWhiteSpace(form.Username) || form.Username.Length > SignIn.MaxUsername || string.IsNullOrEmpty(form.Password)
            ? "Enter your domain username and password."
            : null;
    }
}
