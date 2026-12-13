using System.Security.Claims;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>Company sign-in (CompanySignIn.cs): the button's way to the company and back, the sign-in page picking up what came back, and Settings, Sign-in, Company accounts.</summary>
public static class CompanySignInApi
{
    /// <summary>The claim a session gets when the company signed it in: microsoft or google.</summary>
    public const string Via = "via";

    private const string Path = "/api/signin/company";

    public static void MapCompanySignIn(this WebApplication app)
    {
        // Off to the company. Try it (try=1) is a signed-in administrator trying what is being set up; otherwise it is the setup that is on.
        app.MapGet(Path + "/start", (string? @try, HttpContext context, CompanySignIn company, Accounts accounts, Roles roles) =>
        {
            if (PlainHttp.Exposed(context) || accounts.Directory is null)
            {
                return Results.Redirect("/signin.html");
            }
            var f = company.Now();
            var tries = @try == "1";
            var trying = tries ? context.User.Identity?.Name : null;
            if (tries && (trying is null || !Admin(context, roles)))
            {
                return Results.Redirect("/signin.html");
            }
            if ((trying is null ? f.Live : f.Draft) is not { } setup)
            {
                return Results.Redirect(trying is null ? "/signin.html" : "/#settings/signin");
            }
            // Opened at another address than the one the company sends people back to: start there, so the cookie is where the answer comes.
            var origin = CompanySignIn.Origin(setup.Back);
            if (!string.Equals($"{context.Request.Scheme}://{context.Request.Host.Value}", origin, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Redirect(origin + Path + "/start" + (trying is null ? "" : "?try=1"));
            }
            var (url, browser) = company.Start(setup, trying);
            // Lax, so it comes back with the company's redirect; only this path sees it.
            context.Response.Cookies.Append(CompanySignIn.Cookie, browser, new CookieOptions
                { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = context.Request.IsHttps, Path = Path, MaxAge = CompanySignIn.Life, IsEssential = true });
            return Results.Redirect(url);
        });

        // Back from the company: the code is traded for the ID token and checked, then the account it names is found in AD. What came back waits for the sign-in page (or Try it's window) to pick up.
        app.MapGet(CompanySignIn.BackPath, async (HttpContext context, CompanySignIn company, Accounts accounts, Roles roles, IDirectory directory, IDomainFinder finder, ActivityLog log, TimeProvider clock) =>
        {
            var q = context.Request.Query;
            var browser = context.Request.Cookies[CompanySignIn.Cookie];
            if (company.Take(q["state"], browser) is not { } flow)
            {
                return Results.Redirect("/signin.html?company=gone");
            }
            var f = company.Now();
            var setup = flow.Trying is null ? f.Live : f.Draft;
            var back = flow.Trying is null ? "/signin.html?company=1" : "/signin.html?tried=1";
            var kind = setup?.Kind ?? CompanySignIn.Microsoft;
            var from = ActivityLog.Address(context);
            string? problem = null;
            if (setup is null || setup.Stamp != flow.Stamp || accounts.Directory is not { } d)
            {
                company.Keep(browser!, "Company sign-in was changed or turned off meanwhile. Try again.", kind);
                return Results.Redirect(back);
            }
            var word = CompanySignIn.Word(kind);
            JsonObject? claims = null;
            Found? found = null;
            try
            {
                if (q["error"].Count > 0 || string.IsNullOrEmpty(q["code"]))
                {
                    throw new CompanyProblem(q["error"] == "access_denied" ? $"The sign-in at {word} was cancelled." : $"{word} said: {CompanySignIn.Said(q["error"], q["error_description"])}");
                }
                claims = await company.Redeem(setup, q["code"]!, flow.Verifier, flow.Nonce, context.RequestAborted);
                found = await Account(setup, claims, company, d, roles, directory, finder, context.RequestAborted);
                problem = found.Problem;
            }
            catch (CompanyProblem e)
            {
                problem = e.Message;
            }
            catch (DirectoryProblem e)
            {
                problem = $"Could not look up the account in {d.Domain}: {e.Message}";
            }
            var email = claims is null ? null : CompanySignIn.Email(claims);
            var step = claims is null ? null : CompanySignIn.Step(claims);
            // Each account is set to its password or to the company. One left on its password is not let in this way, and no Google account is linked to it. Try it signs nobody in, so it is not held to that.
            if (problem is null && flow.Trying is null && !company.Uses(found!.User!.Username))
            {
                problem = NotSet(found.User.Username, word);
            }
            if (problem is null && found is { Link: { } sub })
            {
                company.Link(sub, found.User!.Username, email);
            }
            if (flow.Trying is { } by)
            {
                company.Record(new CompanyTry { Stamp = setup.Stamp, At = clock.GetUtcNow().UtcDateTime, By = by, Ok = problem is null, Email = email, Account = found?.User?.Username, Step = step, Problem = problem });
                log.Record(by, from, "access", "company.try", $"Tried {CompanySignIn.Name(kind)} sign-in", problem is null ? "ok" : "failed",
                    problem ?? $"{email} came back as {found!.User!.Username}. {StepWords(word, step!)}");
                return Results.Redirect(back);
            }
            if (problem is not null)
            {
                log.Record(email ?? SignIn.Unknown, from, "sign-in", "signin.failed", "Sign-in failed", "failed", $"With {CompanySignIn.Name(kind)}: {problem}");
                company.Keep(browser!, problem, kind);
                return Results.Redirect(back);
            }
            var user = found!.User!;
            var principal = SignIn.Principal(user.Username, user.Name, SignIn.Directory, d.Stamp, d.Domain, found.Host, user.Groups, SignIn.Stamp(user.PasswordSet));
            ((ClaimsIdentity) principal.Identity!).AddClaim(new Claim(Via, kind));
            company.Keep(browser!, null, kind, principal, user.Name, step == "done");
            return Results.Redirect(back);
        });

        // The sign-in page picks up what came back. The company's own second step counts when its answer says it was done; otherwise Rabbid Lab asks for its code.
        app.MapPost(Path, async (HttpContext context, CompanySignIn company, Roles roles, ActivityLog log, Mfa mfa, PendingSignIns pending, SignInLocks locks, CompanyForm form) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            var outcome = company.Collect(context.Request.Cookies[CompanySignIn.Cookie]);
            context.Response.Cookies.Delete(CompanySignIn.Cookie, new CookieOptions { Path = Path, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Lax });
            if (outcome is null)
            {
                return Results.BadRequest(new { error = "The sign-in timed out. Try again." });
            }
            if (outcome.Problem is not null || outcome.Principal is not { } principal)
            {
                return Results.Json(new { error = outcome.Problem }, statusCode: StatusCodes.Status403Forbidden);
            }
            var who = Who.Of(principal);
            var username = principal.Identity!.Name!;
            var key = SignInLocks.Key(SignIn.Directory, username);
            // Rabbid Lab's own rules come over the company's: a locked account stays locked, and one out of every role gets nothing.
            if (locks.Check(key, SignIn.Asking(context, locks, key)).State == LockState.Locked)
            {
                return SignIn.LockedOut(username);
            }
            if (!roles.CanSignIn(who))
            {
                return Results.Json(new { error = $"Your account is not assigned to a role in {Product.Title}. Ask an administrator to add you to a role." }, statusCode: StatusCodes.Status403Forbidden);
            }
            var word = CompanySignIn.Word(outcome.Kind);
            // Set back to its password since the company answered.
            if (!company.Uses(username))
            {
                return Results.Json(new { error = NotSet(username, word) }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (outcome.Done)
            {
                ((ClaimsIdentity) principal.Identity).AddClaim(new Claim("mfa", "company"));
                return await SignIn.Finish(context, roles, log, locks, principal, outcome.Shown!, [key], "Signed in",
                    $"With {CompanySignIn.Name(outcome.Kind)}, which asked for its second step", form.Notice);
            }
            if (mfa.Has(who))
            {
                return Results.Ok(new { mfa = "code", ticket = pending.Add(principal, outcome.Shown!, null, [key]), skip = SignIn.MaySkipMfa(context), company = word });
            }
            if (mfa.ResetExpired(who))
            {
                log.Record(username, ActivityLog.Address(context), "sign-in", "signin.refused", "Sign-in denied", "failed", "The MFA reset expired. Reset MFA for this account again.");
                return Results.Json(new { error = "Your MFA was reset, but the one-time code has expired. Ask an administrator to reset your MFA again." }, statusCode: StatusCodes.Status403Forbidden);
            }
            return SignIn.SetUpMfa(principal, outcome.Shown!, mfa, pending, SignIn.MaySkipMfa(context), [key], word);
        });

        // Try it's window picks up what it found, then closes; Settings reads it again.
        app.MapGet("/api/settings/signin/company", (HttpContext context, CompanySignIn company, Accounts accounts, Roles roles) =>
        {
            if (!Access.Can(context, Permissions.AccessRoles))
            {
                return Access.NotAllowed();
            }
            var f = company.Now();
            var tried = f.Tried is { } t && t.Stamp == f.Draft?.Stamp ? t : null;
            return Results.Ok(new
            {
                live = Shape(f.Live),
                draft = Shape(f.Draft),
                tried = tried is null ? null : new { ok = tried.Ok, at = tried.At, by = tried.By, email = tried.Email, account = tried.Account, step = tried.Step, problem = tried.Problem },
                people = f.Used.Count,
                last = f.Used.Count == 0 ? (DateTime?) null : f.Used.Values.Max(),
                set = company.People().Count, // how many accounts are set to it
                back = CompanySignIn.BackFor(context.Request),
                domain = accounts.Directory?.Domain,
                admin = Admin(context, roles),
            });
        });

        // Set up: saved, but nobody signs in with it until Try it works and it is turned on.
        app.MapPost("/api/settings/signin/company/setup", (CompanySetupForm form, HttpContext context, CompanySignIn company, Accounts accounts, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.Refuse(context) ?? (Admin(context, roles) ? null : Access.NotAllowed()) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (accounts.Directory is null)
            {
                return Results.BadRequest(new { error = "Company sign-in is for Active Directory accounts. Set up Active Directory first." });
            }
            if (CompanySignIn.BackFor(context.Request) is not { } back)
            {
                return Results.BadRequest(new { error = "Open the console at its HTTPS address first. Microsoft and Google only send people back to an HTTPS address." });
            }
            var f = company.Now();
            var id = form.ClientId?.Trim().ToLowerInvariant();
            var keeps = new[] { f.Draft, f.Live }.Any(s => s is not null && s.Kind == form.Kind && s.ClientId == id && s.Secret.Length > 0);
            if (CompanySignIn.Problem(form.Kind, form.Tenant, form.Domain, form.ClientId, form.Secret, keeps) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            var draft = company.SaveDraft(form.Kind!, form.Tenant, form.Domain, form.ClientId!, form.Secret, back, context.User.Identity!.Name!);
            log.Record(context, "access", "company.setup", $"Set up {CompanySignIn.Name(draft.Kind)} sign-in", "ok", "Not on yet: Try it, then Turn on");
            return Results.Ok(new { draft = Shape(draft) });
        });

        // On: the button shows on the sign-in page. It switches nobody: each account is set to it afterwards, in Roles and people.
        app.MapPost("/api/settings/signin/company/on", (HttpContext context, CompanySignIn company, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.Refuse(context) ?? (Admin(context, roles) ? null : Access.NotAllowed()) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (company.Unready(context.User.Identity!.Name!) is { } why)
            {
                return Results.BadRequest(new { error = why });
            }
            var on = company.TurnOn();
            log.Record(context, "access", "company.on", $"Turned on {CompanySignIn.Name(on.Kind)} sign-in", "ok",
                $"The accounts set to it in Roles and people sign in with {CompanySignIn.Word(on.Kind)}. The others keep their password and code");
            return Results.Ok(new { live = Shape(on) });
        });

        // Off: every AD account signs in with its password and code again from its next sign-in, and none stays set to the company.
        app.MapPost("/api/settings/signin/company/off", (HttpContext context, CompanySignIn company, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.Refuse(context) ?? (Admin(context, roles) ? null : Access.NotAllowed()) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (company.TurnOff() is { } was)
            {
                log.Record(context, "access", "company.off", $"Turned off {CompanySignIn.Name(was.Kind)} sign-in", "ok", "AD accounts sign in with their password and code from their next sign-in");
            }
            return Results.Ok(new { live = (object?) null });
        });

        // How an account signs in: with the company, or with its password and code. Set on the account or for many at once, from Roles and people. From each one's next sign-in the other way is refused.
        app.MapPost("/api/settings/signin/company/people", (CompanyPeopleForm form, HttpContext context, CompanySignIn company, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.Refuse(context) ?? (Admin(context, roles) ? null : Access.NotAllowed()) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (company.Live is not { } live)
            {
                return Results.BadRequest(new { error = "Company sign-in is not on. Turn it on in Settings, Sign-in first." });
            }
            if (form.With is not ("company" or "password") || form.Usernames is not { Length: > 0 and <= MostPeople })
            {
                return Results.BadRequest(new { error = "Select the accounts, and what they sign in with." });
            }
            // Only AD accounts of the domain that is set up, as they are known here: the company's answer is matched to nothing else.
            var known = roles.Snapshot().People.Where(p => p.Source == SignIn.Directory && !p.Username.Contains('@')).ToDictionary(p => p.Username, StringComparer.OrdinalIgnoreCase);
            if (form.Usernames.FirstOrDefault(u => u is null || !known.ContainsKey(u)) is { } unknown)
            {
                return Results.BadRequest(new { error = $"{unknown} is not an Active Directory account that has signed in here." });
            }
            var with = form.With == "company";
            var changed = company.Set(form.Usernames!, with);
            foreach (var username in changed)
            {
                log.Record(context, "access", "company.person", $"Set {known[username].Username} to sign in with {(with ? CompanySignIn.Name(live.Kind) : "a password and a code")}", "ok",
                    with ? "Its password is not used here from the next sign-in, except on the server itself" : $"{CompanySignIn.Word(live.Kind)} is refused for it from the next sign-in");
            }
            return Results.Ok(new { changed = changed.Select(u => known[u].Username), with = form.With });
        });
    }

    /// <summary>The most accounts one change takes.</summary>
    private const int MostPeople = 500;

    /// <summary>Said to someone the company signed in whose account is left on its password.</summary>
    private static string NotSet(string username, string word) =>
        $"{username} signs in with its password and code here, not with {word}. An administrator can change that in Roles and people.";

    /// <summary>What a setup is, without its secret.</summary>
    private static object? Shape(CompanySetup? s) => s is null ? null
        : new { kind = s.Kind, name = CompanySignIn.Name(s.Kind), word = CompanySignIn.Word(s.Kind), tenant = s.Tenant, domain = s.Domain, clientId = s.ClientId, back = s.Back, at = s.At, by = s.By };

    /// <summary>Only an administrator sets up, turns on or turns off company sign-in: whoever does decides who can sign in here as anyone.</summary>
    private static bool Admin(HttpContext context, Roles roles) =>
        context.User.Identity?.IsAuthenticated == true && roles.Of(Who.Of(context.User)).Any(r => r.Id == Roles.Admin);

    private static string StepWords(string word, string step) => step switch
    {
        "done" => $"{word} said a second step was done.",
        "skipped" => $"{word} said no second step was done, so {Product.Title} asks for its code.",
        _ => $"{word} did not say whether a second step was done, so {Product.Title} asks for its code every time.",
    };

    /// <summary>The AD account a company account signs in as, and the Google account to link to it, or why it can't sign in.</summary>
    private sealed record Found(DirectoryUser? User, string Host, string? Problem, string? Link = null);

    private static async Task<Found> Account(CompanySetup setup, JsonObject claims, CompanySignIn company, DirectorySignIn d, Roles roles, IDirectory directory, IDomainFinder finder, CancellationToken stop)
    {
        var host = await finder.Host(d.Domain, d.Server, stop);
        var email = CompanySignIn.Email(claims) ?? "That account";
        var word = CompanySignIn.Word(setup.Kind);
        DirectoryUser? user;
        string? link = null;
        if (setup.Kind == CompanySignIn.Microsoft)
        {
            // Matched by the SID of the AD account it was synced from, never by name or email.
            if (CompanySignIn.Text(claims, "onprem_sid") is not { } sid)
            {
                return new Found(null, host, $"{email} is not synced from Active Directory, or the app does not send onprem_sid. Only accounts synced from {d.Domain} can sign in with Microsoft 365.");
            }
            user = await directory.Match(d.Domain, host, "sid", sid, roles.Groups(), stop);
            if (user is null)
            {
                return new Found(null, host, $"{email} has no account in {d.Domain} that is turned on.");
            }
        }
        else
        {
            // By email the first time, then by Google's own ID for the account, so a changed email can't move it to someone else.
            var sub = CompanySignIn.Text(claims, "sub") ?? throw new CompanyProblem("Google sent no account ID.");
            if (company.LinkOf(sub) is { } linked)
            {
                user = await directory.Match(d.Domain, host, "account", linked.Username, roles.Groups(), stop);
                if (user is null)
                {
                    return new Found(null, host, $"{email} signs in as {linked.Username}, which is no longer turned on in {d.Domain}.");
                }
            }
            else
            {
                user = await directory.Match(d.Domain, host, "email", CompanySignIn.Text(claims, "email") ?? "", roles.Groups(), stop);
                if (user is null)
                {
                    return new Found(null, host, $"No account in {d.Domain} that is turned on has the email {email}.");
                }
                if (company.LinkedElsewhere(user.Username, sub))
                {
                    return new Found(null, host, $"{user.Username} already signs in with another Google account.");
                }
                link = sub;
            }
        }
        if (!roles.CanSignIn(new Who(SignIn.Directory, user.Username, d.Domain, user.Groups)))
        {
            return new Found(user, host, $"{word} signed you in as {email}, but {user.Username} has no role in {Product.Title}. Ask your administrator.");
        }
        return new Found(user, host, null, link);
    }
}

public sealed record CompanyForm(string? Notice = null);

public sealed record CompanyPeopleForm(string[]? Usernames, string? With);

public sealed record CompanySetupForm(string? Kind, string? Tenant, string? Domain, string? ClientId, string? Secret);
