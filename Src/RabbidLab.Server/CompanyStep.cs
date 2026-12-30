namespace RabbidLab.Server;

/// <summary>signing in with the company: the browser comes back from there, and then the sign-in page picks it up</summary>
public sealed class CompanyStep(
    CompanySignIn company,
    CompanyFlows flows,
    CompanyTokens tokens,
    CompanyAccounts matcher,
    Accounts accounts,
    Roles roles,
    ActivityLog log,
    SignInLocks locks,
    SignInSteps steps,
    TimeProvider clock)
{
    /// <summary>gives the page the browser goes to next</summary>
    public async Task<string> ComeBack(HttpContext context)
    {
        var browser = context.Request.Cookies[CompanyFlows.Cookie];
        if (flows.Take(context.Request.Query["state"], browser) is not { } flow)
        {
            return "/signin.html?company=gone";
        }

        var isTry = flow.Trying is not null;
        var setup = isTry ? company.Read().Draft : company.Read().Live;
        var page = isTry ? "/signin.html?tried=1" : "/signin.html?company=1";
        if (setup is null || setup.Stamp != flow.Stamp || accounts.Directory is not { } setUp)
        {
            var kind = setup?.Kind ?? CompanySignIn.Microsoft;
            flows.Keep(browser!, new CompanyOutcome(kind, "Company sign-in was changed or turned off meanwhile. Try again."));
            return page;
        }

        var answer = await Read(context, setup, flow, setUp);
        if (flow.Trying is { } by)
        {
            RecordTry(context, setup, answer, by);
        }
        else
        {
            flows.Keep(browser!, Outcome(context, setup, answer, setUp));
        }

        return page;
    }

    /// <summary>our own rules still count: a locked account stays locked, and without a role there's nothing to see</summary>
    public async Task<IResult> PickUp(HttpContext context, CompanyForm form)
    {
        var outcome = flows.Collect(context.Request.Cookies[CompanyFlows.Cookie]);
        context.Response.Cookies.Delete(CompanyFlows.Cookie, CompanySignInApi.CookieFor(context.Request));
        if (outcome is null)
        {
            return Results.BadRequest(new { error = "The sign-in timed out. Try again." });
        }

        if (outcome.Problem is not null || outcome.Principal is not { } principal)
        {
            return Access.Forbidden(outcome.Problem ?? "");
        }

        var name = CompanySignIn.Name(outcome.Kind);
        var word = CompanySignIn.Word(outcome.Kind);
        var username = principal.Identity!.Name!;
        var key = SignInLocks.Key(SignIn.Directory, username);
        if (locks.IsAnyLocked(context, [key]))
        {
            return SignInAnswers.LockedOut(username);
        }

        if (!roles.CanSignIn(Who.Of(principal)))
        {
            return SignInAnswers.NoRole();
        }

        // somebody set it back to its password meanwhile
        if (!company.Uses(username))
        {
            return Access.Forbidden(NotSet(username, word));
        }

        var entering = new Entering(principal, outcome.Name, [key]) { Accepted = form.Notice, Company = word };
        if (!outcome.IsDone)
        {
            return steps.AskForCode(context, entering);
        }

        entering.AddClaim("mfa", "company");
        return await steps.Finish(context, entering with { Detail = $"With {name}, which asked for its second step" });
    }

    private async Task<Answer> Read(HttpContext context, CompanySetup setup, CompanyFlow flow, DirectorySignIn setUp)
    {
        var answer = new Answer();
        try
        {
            answer.Claims = await tokens.Redeem(setup, flow, CodeIn(context.Request.Query, setup), context.RequestAborted);
            answer.Match = await matcher.Find(setup, answer.Claims, setUp, context.RequestAborted);
            answer.Problem = answer.Match.Problem;
        }
        catch (CompanyProblem e)
        {
            answer.Problem = e.Message;
        }
        catch (DirectoryProblem e)
        {
            answer.Problem = $"Could not look up the account in {setUp.Domain}: {e.Message}";
        }

        if (answer.Problem is not null || answer.Match?.User is not { } user)
        {
            return answer;
        }

        // Try it signs nobody in, so that one works before the account is set to it
        if (flow.Trying is null && !company.Uses(user.Username))
        {
            answer.Problem = NotSet(user.Username, CompanySignIn.Word(setup.Kind));
            return answer;
        }

        if (answer.Match.Link is { } subject)
        {
            company.Link(subject, user.Username, answer.Claims?.Email);
        }

        return answer;
    }

    private static string CodeIn(IQueryCollection query, CompanySetup setup)
    {
        var code = query["code"].ToString();
        if (query["error"].Count == 0 && code.Length > 0)
        {
            return code;
        }

        var word = CompanySignIn.Word(setup.Kind);
        throw new CompanyProblem(
            query["error"] == "access_denied"
                ? $"The sign-in at {word} was cancelled."
                : $"{word} said: {CompanyTokens.ReasonIn(query["error"], query["error_description"])}");
    }

    private void RecordTry(HttpContext context, CompanySetup setup, Answer answer, string by)
    {
        company.SaveTry(new CompanyTry
        {
            Stamp = setup.Stamp,
            At = clock.GetUtcNow().UtcDateTime,
            By = by,
            Ok = answer.Problem is null,
            Email = answer.Claims?.Email,
            Account = answer.Match?.User?.Username,
            Step = answer.Claims?.Step,
            Problem = answer.Problem,
        });

        var detail = answer.Problem
            ?? $"{answer.Claims?.Email} came back as {answer.Match?.User?.Username}. {StepWords(setup.Kind, answer.Claims?.Step)}";
        log.Record(
            by,
            ActivityLog.Address(context),
            "access",
            "company.try",
            $"Tried {CompanySignIn.Name(setup.Kind)} sign-in",
            answer.Problem is null ? "ok" : "failed",
            detail);
    }

    private CompanyOutcome Outcome(HttpContext context, CompanySetup setup, Answer answer, DirectorySignIn setUp)
    {
        if (answer.Problem is not null || answer.Match?.User is not { } user)
        {
            log.Record(
                answer.Claims?.Email ?? SignIn.Unknown,
                ActivityLog.Address(context),
                "sign-in",
                "signin.failed",
                "Sign-in failed",
                "failed",
                $"With {CompanySignIn.Name(setup.Kind)}: {answer.Problem}");
            return new CompanyOutcome(setup.Kind, answer.Problem);
        }

        var signedIn = new SignedIn(SignIn.Directory, user.Username, user.Name, setUp.Stamp)
        {
            Domain = setUp.Domain,
            Server = answer.Match.Host,
            Groups = user.Groups,
            PasswordSet = user.PasswordSet,
            Company = setup.Kind,
        };
        return new CompanyOutcome(setup.Kind)
        {
            Principal = signedIn.ToPrincipal(),
            Name = user.Name,
            IsDone = answer.Claims?.Step == CompanyClaims.Done,
        };
    }

    private static string NotSet(string username, string word) =>
        $"{username} signs in with its password and code here, not with {word}. An administrator can change that in Roles and people.";

    private static string StepWords(string kind, string? step)
    {
        var word = CompanySignIn.Word(kind);
        return step switch
        {
            CompanyClaims.Done => $"{word} said a second step was done.",
            CompanyClaims.Skipped => $"{word} said no second step was done, so {Product.Title} asks for its code.",
            _ => $"{word} did not say whether a second step was done, so {Product.Title} asks for its code every time.",
        };
    }

    /// <summary>how far it got before something went wrong</summary>
    private sealed class Answer
    {
        public CompanyClaims? Claims { get; set; }

        public CompanyMatch? Match { get; set; }

        public string? Problem { get; set; }
    }
}
