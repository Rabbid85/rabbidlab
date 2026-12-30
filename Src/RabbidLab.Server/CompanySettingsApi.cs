namespace RabbidLab.Server;

/// <summary>With is company or password</summary>
public sealed record CompanyPeopleForm(string?[]? Usernames, string? With);

/// <summary>Settings, Sign-in, Company accounts. Only for administrators, it decides who can sign in as anybody</summary>
public static class CompanySettingsApi
{
    private const string Path = "/api/settings/signin/company";
    private const int MostPeople = 500;

    public static void MapCompanySettingsApi(this WebApplication app)
    {
        app.MapGet(Path, Read);
        app.MapPost($"{Path}/setup", SetUp);
        app.MapPost($"{Path}/on", TurnOn);
        app.MapPost($"{Path}/off", TurnOff);
        app.MapPost($"{Path}/people", SetPeople);
    }

    internal static bool IsAdmin(HttpContext context, Roles roles) =>
        context.User.Identity?.IsAuthenticated == true && roles.IsAdmin(Who.Of(context.User));

    private static IResult Read(HttpContext context, CompanySignIn company, Accounts accounts, Roles roles)
    {
        if (!Access.Can(context, Permissions.AccessRoles))
        {
            return Access.NotAllowed();
        }

        var all = company.Read();
        return Results.Ok(new
        {
            live = Describe(all.Live),
            draft = Describe(all.Draft),
            tried = all.Tried?.Stamp == all.Draft?.Stamp ? Describe(all.Tried) : null,
            people = all.Used.Count,
            last = all.Used.Count == 0 ? (DateTime?) null : all.Used.Values.Max(),
            set = company.People().Count,
            back = CompanyFlows.BackFor(context.Request),
            domain = accounts.Directory?.Domain,
            admin = IsAdmin(context, roles),
        });
    }

    // saved, but nobody signs in with it before it's tried and turned on
    private static IResult SetUp(
        CompanySetupForm form,
        HttpContext context,
        CompanySignIn company,
        Accounts accounts,
        Roles roles,
        Confirmations confirm,
        ActivityLog log)
    {
        if (Refuse(context, roles, confirm) is { } refused)
        {
            return refused;
        }

        if (accounts.Directory is null)
        {
            return Bad("Company sign-in is for Active Directory accounts. Set up Active Directory first.");
        }

        if (CompanyFlows.BackFor(context.Request) is not { } back)
        {
            return Bad("Open the console at its HTTPS address first. Microsoft and Google only send people back to an HTTPS address.");
        }

        if (company.SaveDraft(form, back, context.User.Identity!.Name!) is { } problem)
        {
            return Bad(problem);
        }

        var name = CompanySignIn.Name(form.Kind!);
        log.Record(context, "access", "company.setup", $"Set up {name} sign-in", "ok", "Not on yet: Try it, then Turn on");
        return Results.Ok(new { draft = Describe(company.Read().Draft) });
    }

    private static IResult TurnOn(HttpContext context, CompanySignIn company, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Refuse(context, roles, confirm) is { } refused)
        {
            return refused;
        }

        if (company.NotReady(context.User.Identity!.Name!) is { } problem)
        {
            return Bad(problem);
        }

        var live = company.TurnOn();
        log.Record(
            context,
            "access",
            "company.on",
            $"Turned on {CompanySignIn.Name(live.Kind)} sign-in",
            "ok",
            $"The accounts set to it in Roles and people sign in with {CompanySignIn.Word(live.Kind)}. "
                + "The others keep their password and code");
        return Results.Ok(new { live = Describe(live) });
    }

    private static IResult TurnOff(HttpContext context, CompanySignIn company, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Refuse(context, roles, confirm) is { } refused)
        {
            return refused;
        }

        if (company.TurnOff() is { } was)
        {
            log.Record(
                context,
                "access",
                "company.off",
                $"Turned off {CompanySignIn.Name(was.Kind)} sign-in",
                "ok",
                "AD accounts sign in with their password and code from their next sign-in");
        }

        return Results.Ok(new { live = (object?) null });
    }

    // counts from everybody's next sign-in
    private static IResult SetPeople(
        CompanyPeopleForm form,
        HttpContext context,
        CompanySignIn company,
        Roles roles,
        Confirmations confirm,
        ActivityLog log)
    {
        if (Refuse(context, roles, confirm) is { } refused)
        {
            return refused;
        }

        if (company.Live is not { } live)
        {
            return Bad("Company sign-in is not on. Turn it on in Settings, Sign-in first.");
        }

        var usernames = form.Usernames?.OfType<string>().ToList() ?? [];
        if (form.With is not ("company" or "password") || usernames.Count is 0 or > MostPeople || usernames.Count != form.Usernames!.Length)
        {
            return Bad("Select the accounts, and what they sign in with.");
        }

        // a domain account from somewhere else has an @ in it, the company can't tell us about those
        var known = roles.Snapshot().People
            .Where(person => person.Source == SignIn.Directory && !person.Username.Contains('@'))
            .ToDictionary(person => person.Username, person => person.Username, StringComparer.OrdinalIgnoreCase);
        if (usernames.Find(username => !known.ContainsKey(username)) is { } unknown)
        {
            return Bad($"{unknown} is not an Active Directory account that has signed in here.");
        }

        var isCompany = form.With == "company";
        var changed = company.Set(usernames, isCompany).Select(username => known[username]).ToList();
        foreach (var username in changed)
        {
            RecordPerson(context, log, live, username, isCompany);
        }

        return Results.Ok(new { changed, with = form.With });
    }

    private static void RecordPerson(HttpContext context, ActivityLog log, CompanySetup live, string username, bool isCompany)
    {
        var way = isCompany ? CompanySignIn.Name(live.Kind) : "a password and a code";
        var detail = isCompany
            ? "Its password is not used here from the next sign-in, except on the server itself"
            : $"{CompanySignIn.Word(live.Kind)} is refused for it from the next sign-in";
        log.Record(context, "access", "company.person", $"Set {username} to sign in with {way}", "ok", detail, target: username);
    }

    private static IResult? Refuse(HttpContext context, Roles roles, Confirmations confirm) =>
        Access.Refuse(context) ?? (IsAdmin(context, roles) ? confirm.Refuse(context) : Access.NotAllowed());

    private static IResult Bad(string error) => Results.BadRequest(new { error });

    // never the secret
    private static object? Describe(CompanySetup? setup) => setup is null ? null : new
    {
        kind = setup.Kind,
        name = CompanySignIn.Name(setup.Kind),
        word = CompanySignIn.Word(setup.Kind),
        tenant = setup.Tenant,
        domain = setup.Domain,
        clientId = setup.ClientId,
        back = setup.Back,
        at = setup.At,
        by = setup.By,
    };

    private static object? Describe(CompanyTry? tried) => tried is null ? null : new
    {
        ok = tried.Ok,
        at = tried.At,
        by = tried.By,
        email = tried.Email,
        account = tried.Account,
        step = tried.Step,
        problem = tried.Problem,
    };
}
