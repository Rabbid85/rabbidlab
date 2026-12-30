namespace RabbidLab.Server;

/// <summary>the username and password, checked here, by Windows or by the domain</summary>
public sealed class PasswordStep(
    Accounts accounts,
    Roles roles,
    ActivityLog log,
    IDirectory directory,
    IDomainFinder finder,
    IWindowsAccounts windows,
    SignInDomains domains,
    Mfa mfa,
    SignInLocks locks,
    SettingsStore settings,
    CompanySignIn company,
    SignInSteps steps)
{
    private const string WrongText = "The username or password is incorrect.";
    private const string WrongWithCode = "The username, password or code is incorrect.";

    // once a password is being checked it gets counted, hanging up doesn't make it free
    private static readonly CancellationToken NoStop = CancellationToken.None;

    public async Task<IResult> Check(HttpContext context, SignInForm form)
    {
        var typed = form.Username?.Trim() ?? "";
        if (typed.Length > SignIn.MaxUsername)
        {
            return Results.BadRequest(new { error = "The username is too long." });
        }

        // .\name is one of our own, the way Windows does it for the computer itself
        var isDotted = typed.StartsWith(@".\", StringComparison.Ordinal) || typed.StartsWith("./", StringComparison.Ordinal);
        var name = isDotted ? typed[2..] : typed;
        var setUp = accounts.Directory;
        var domain = form.Local || isDotted ? null : setUp;
        if (domain is not null && RefuseCompanyAccount(context, form, domain, name) is { } refused)
        {
            return refused;
        }

        var key = name.Length == 0 ? null : SignInLocks.Key(domain is null ? SignIn.Local : SignIn.Directory, name);
        var asker = key is null ? default : locks.AskerFor(context, key);
        LockAnswer standing = default;
        using var turn = key is null ? null : locks.Begin(key, asker, out standing);

        // a locked administrator gets back in with the password and a code
        var isLocked = standing.State == LockState.Locked;
        var isUnlocking = isLocked && !string.IsNullOrWhiteSpace(form.Code);
        if (isLocked && !isUnlocking)
        {
            return SignInAnswers.LockedOut(name);
        }

        if (standing.Seconds > 0)
        {
            return SignInAnswers.TooSoon(standing.Seconds, isUnlocking);
        }

        var attempt = new Attempt(context, form, name)
        {
            Key = key,
            Asker = asker,
            IsUnlocking = isUnlocking,
            Most = SignInLocks.Choices.Contains(settings.Current.LockAfter) ? settings.Current.LockAfter : SignInLocks.Most,
        };
        return domain is null ? await CheckHere(attempt) : await CheckDomain(attempt, domain);
    }

    // before anything is checked, so its password never goes to the domain
    private IResult? RefuseCompanyAccount(HttpContext context, SignInForm form, DirectorySignIn setUp, string name)
    {
        if (AtServer.Here(context) || company.Live is not { } live)
        {
            return null;
        }

        var isOurs = string.IsNullOrWhiteSpace(form.Domain) || SignInDomains.Clean(form.Domain) == setUp.Domain;
        if (!isOurs || !company.Uses(Ldap.Account(name)))
        {
            return null;
        }

        var word = CompanySignIn.Word(live.Kind);
        var reason = $"This account is set to {CompanySignIn.Name(live.Kind)} sign-in, so its password is not used here.";
        return Results.Json(
            new { error = $"Sign in with {word}. {reason}", company = true },
            statusCode: StatusCodes.Status403Forbidden);
    }

    private async Task<IResult> CheckHere(Attempt attempt)
    {
        var name = attempt.Name;
        var account = accounts.Find(name);
        if (attempt.IsUnlocking && !HasRightCode(attempt, account is null ? WindowsUser(name) : LocalUser(account)))
        {
            return Fail(attempt, account is null ? SignIn.Unknown : name, account is not null, "Locked out. The code is incorrect.");
        }

        var windowsName = NameOnThisComputer(name);
        if (await FindHere(attempt, windowsName) is { } found)
        {
            return await Enter(attempt, found);
        }

        // Windows is asked for every name, or the time it takes would say which ones exist
        var isInWindows = await windows.Recheck(windowsName, NoStop) is { Found: true };
        var isKnown = account is not null || isInWindows;
        return Fail(attempt, isKnown ? name : SignIn.Unknown, isKnown);
    }

    private async Task<SignedIn?> FindHere(Attempt attempt, string windowsName)
    {
        if (accounts.Check(attempt.Name, attempt.Form.Password) is { } account)
        {
            return new SignedIn(SignIn.Local, account.Username, account.Username, account.Stamp);
        }

        if (await windows.Administrator(windowsName, attempt.Password, NoStop) is not { } admin)
        {
            return null;
        }

        var now = await windows.Recheck(admin, NoStop);
        return new SignedIn(SignIn.Windows, $@"{Environment.MachineName}\{admin}", admin, SignIn.Windows)
        {
            Domain = Environment.MachineName,
            PasswordSet = now?.PasswordSet,
        };
    }

    // empty for a name with any other domain in it, Windows would ask that domain and the lock there wouldn't count
    private static string NameOnThisComputer(string name)
    {
        var computer = $@"{Environment.MachineName}\";
        if (name.StartsWith(computer, StringComparison.OrdinalIgnoreCase))
        {
            return name[computer.Length..];
        }

        return name.Contains('\\') || name.Contains('@') ? "" : name;
    }

    private async Task<IResult> CheckDomain(Attempt attempt, DirectorySignIn setUp)
    {
        var form = attempt.Form;
        var domain = string.IsNullOrWhiteSpace(form.Domain) ? setUp.Domain : SignInDomains.Clean(form.Domain);
        if (!await domains.IsAllowed(domain, setUp.Domain, attempt.Context.RequestAborted))
        {
            return Results.BadRequest(new { error = SignInDomains.NotTrusted(domain, setUp.Domain) });
        }

        // it has to be one DNS lists, or somebody could have the password sent to their own server
        var chosen = PlainText.Trimmed(form.Server)?.ToLowerInvariant();
        if (chosen is not null && !(await finder.Controllers(domain, attempt.Context.RequestAborted)).Any(found => found.Name == chosen))
        {
            return Results.BadRequest(new { error = $"{chosen} is not a domain controller in {domain}." });
        }

        return await AskDomain(attempt, setUp, domain, chosen);
    }

    private async Task<IResult> AskDomain(Attempt attempt, DirectorySignIn setUp, string domain, string? chosen)
    {
        var account = Ldap.Account(attempt.Name);
        var username = SignInDomains.UsernameOf(account, domain, setUp.Domain);
        var logged = KnownName(account, username);
        if (attempt.IsUnlocking && !HasRightCode(attempt, new Who(SignIn.Directory, username, domain, [])))
        {
            return Fail(attempt, logged, logged != SignIn.Unknown, "Locked out. The code is incorrect.");
        }

        DirectoryUser? user;
        string host;
        try
        {
            host = await finder.Host(domain, chosen ?? (domain == setUp.Domain ? setUp.Server : null), NoStop);

            // every wrong one here counts in the domain too, so we lock one before it would
            attempt.Most = await domains.MostTries(domain, attempt.Most, NoStop);
            user = await directory.SignIn(domain, host, roles.Groups(), attempt.Name, attempt.Password, NoStop);
        }
        catch (DirectoryProblem e)
        {
            log.Record(logged, attempt.Address, "sign-in", "signin.failed", "Sign-in failed", "failed", e.Message);
            return Results.Json(
                new { error = $"Could not verify your password with {domain}: {e.Message}" },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (user is null)
        {
            // a real account is kept by its name, so it shows up in Settings when it locks
            var isFound = await directory.Recheck(domain, host, account, [], NoStop) is { Found: true };
            return Fail(attempt, logged, isFound || logged != SignIn.Unknown);
        }

        var signedInAs = SignInDomains.UsernameOf(user.Username, domain, setUp.Domain);
        var found = new SignedIn(SignIn.Directory, signedInAs, user.Name, setUp.Stamp)
        {
            Domain = domain,
            Server = host,
            Groups = user.Groups,
            PasswordSet = user.PasswordSet,
        };
        return await EnterFromDomain(attempt, found);
    }

    private async Task<IResult> EnterFromDomain(Attempt attempt, SignedIn found)
    {
        // some other spelling of an account that signs in with the company, it doesn't get to test the password
        if (!AtServer.Here(attempt.Context) && company.Live is { } live && company.Uses(found.Username))
        {
            var name = CompanySignIn.Name(live.Kind);
            return Fail(attempt, found.Username, true, $"Correct password, but the account is set to sign in with {name}");
        }

        if (roles.CanSignIn(new Who(SignIn.Directory, found.Username, found.Domain, found.Groups)))
        {
            return await Enter(attempt, found);
        }

        log.Record(
            found.Username,
            attempt.Address,
            "sign-in",
            "signin.refused",
            "Sign-in denied",
            "failed",
            "Not assigned to any role");
        return SignInAnswers.NoRole();
    }

    // the password was right, nobody is signed in yet
    private async Task<IResult> Enter(Attempt attempt, SignedIn found)
    {
        // counted under the account's own name too, or another spelling of it would start from zero
        var counted = SignInLocks.Key(found.Source, found.Username);
        if (counted != attempt.Key && locks.Check(counted, locks.AskerFor(attempt.Context, counted)).State != LockState.Open)
        {
            return Fail(
                attempt,
                found.Username,
                true,
                "Correct password, but the account is locked out or delayed under its own username");
        }

        string[] keys = attempt.Key is null || attempt.Key == counted ? [counted] : [counted, attempt.Key];
        var entering = new Entering(found.ToPrincipal(), found.Name, keys) { Accepted = attempt.Form.Notice };
        return attempt.IsUnlocking ? await Unlock(attempt, entering) : steps.AskForCode(attempt.Context, entering);
    }

    // only an administrator, and only with their own code
    private async Task<IResult> Unlock(Attempt attempt, Entering entering)
    {
        var who = entering.Who;
        var isTheirCode = attempt.Proven is { } proven
            && proven.Source == who.Source
            && string.Equals(proven.Username, who.Username, StringComparison.OrdinalIgnoreCase);
        if (!isTheirCode || !roles.CanSignIn(who) || !roles.IsAdmin(who))
        {
            return Fail(attempt, who.Username, true, "Locked out. The code does not belong to this administrator.");
        }

        locks.Unlock(attempt.Key!);
        entering.AddClaim("mfa", "1");
        log.Record(
            who.Username,
            attempt.Address,
            "sign-in",
            "signin.unlock",
            "Unlocked their own sign-in",
            "ok",
            "Using the password and the authenticator code");
        return await steps.Finish(attempt.Context, entering);
    }

    // comes before the password, without the app no password is even looked at
    private bool HasRightCode(Attempt attempt, Who who)
    {
        if (mfa.Check(who, attempt.Form.Code) != MfaAnswer.Right)
        {
            return false;
        }

        attempt.Proven = who;
        return true;
    }

    private IResult Fail(Attempt attempt, string by, bool isKnown, string? detail = null)
    {
        log.Record(by, attempt.Address, "sign-in", "signin.failed", "Sign-in failed", "failed", detail);
        if (attempt.Key is not { } key)
        {
            return SignInAnswers.Wrong(WrongText);
        }

        var now = locks.Wrong(new WrongTry(key, attempt.Address, attempt.Asker)
        {
            IsKnown = isKnown,
            Most = attempt.Most,
            IsHeavy = attempt.IsUnlocking && attempt.Proven is not null,
        });
        if (now.Just)
        {
            log.Record(by, attempt.Address, "sign-in", "signin.locked", "Locked out", "failed", "Too many incorrect passwords");
        }

        var isLocked = now.State == LockState.Locked;
        return Results.Json(
            new { error = WrongWords(attempt, isLocked), wait = now.Seconds, locked = isLocked },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    private static string WrongWords(Attempt attempt, bool isLocked)
    {
        if (attempt.IsUnlocking)
        {
            return WrongWithCode;
        }

        return isLocked ? SignInAnswers.LockedText(attempt.Name) : WrongText;
    }

    private static Who LocalUser(LocalAccount account) => new(SignIn.Local, account.Username, null, []);

    private static Who WindowsUser(string name) =>
        new(SignIn.Windows, $@"{Environment.MachineName}\{Ldap.Account(name)}", Environment.MachineName, []);

    // only a name that signed in here before goes in the log, the others may be a password in the wrong box
    private string KnownName(string account, string username)
    {
        if (account.Length == 0)
        {
            return SignIn.Unknown;
        }

        var person = roles.Snapshot().People.FirstOrDefault(person =>
            person.Source == SignIn.Directory && string.Equals(person.Username, username, StringComparison.OrdinalIgnoreCase));
        return person?.Username ?? SignIn.Unknown;
    }

    /// <summary>one try, from the form to the answer</summary>
    private sealed class Attempt(HttpContext context, SignInForm form, string name)
    {
        public HttpContext Context => context;

        public SignInForm Form => form;

        /// <summary>without the .\ in front</summary>
        public string Name => name;

        public string Password => form.Password ?? "";

        public string? Address { get; } = ActivityLog.Address(context);

        /// <summary>what a wrong one is counted under, null when no name was typed</summary>
        public string? Key { get; init; }

        public Asker Asker { get; init; }

        public bool IsUnlocking { get; init; }

        /// <summary>wrong ones before the name locks</summary>
        public int Most { get; set; }

        /// <summary>whose code it was, once that checked out</summary>
        public Who? Proven { get; set; }
    }
}
