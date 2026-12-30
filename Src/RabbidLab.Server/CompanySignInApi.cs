namespace RabbidLab.Server;

public sealed record CompanyForm(string? Notice = null);

/// <summary>the button on the sign-in page: off to the company, back from it, and in</summary>
public static class CompanySignInApi
{
    private const string Path = "/api/signin/company";

    public static void AddCompanySignIn(this IServiceCollection services)
    {
        services.AddSingleton(_ => new CompanyHttp());
        services.AddSingleton<CompanySignIn>();
        services.AddSingleton<CompanyFlows>();
        services.AddSingleton<CompanyTokens>();
        services.AddSingleton<CompanyAccounts>();
        services.AddSingleton<CompanyStep>();
    }

    public static void MapCompanySignIn(this WebApplication app)
    {
        app.MapGet($"{Path}/start", Start);
        app.MapGet(CompanyFlows.BackPath, ComeBack);
        app.MapPost(Path, PickUp);
        app.MapCompanySettingsApi();
    }

    /// <summary>lax, or it wouldn't come back with the company's redirect. Only this path ever sees it</summary>
    internal static CookieOptions CookieFor(HttpRequest request) => new()
    {
        SameSite = SameSiteMode.Lax,
        Secure = request.IsHttps,
        Path = Path,
    };

    // try=1 is an administrator trying what isn't on yet
    private static IResult Start(
        string? @try,
        HttpContext context,
        CompanySignIn company,
        CompanyFlows flows,
        Accounts accounts,
        Roles roles)
    {
        var signIn = Results.Redirect("/signin.html");
        if (PlainHttp.Exposed(context) || accounts.Directory is null)
        {
            return signIn;
        }

        var isTry = @try == "1";
        if (isTry && !CompanySettingsApi.IsAdmin(context, roles))
        {
            return signIn;
        }

        var setup = isTry ? company.Read().Draft : company.Read().Live;
        if (setup is null)
        {
            return isTry ? Results.Redirect("/#settings/signin") : signIn;
        }

        // the cookie has to be at the address the company sends them back to
        var origin = CompanyFlows.OriginOf(setup.Back);
        var here = $"{context.Request.Scheme}://{context.Request.Host.Value}";
        if (!string.Equals(here, origin, StringComparison.OrdinalIgnoreCase))
        {
            return Results.Redirect($"{origin}{Path}/start{(isTry ? "?try=1" : "")}");
        }

        var (url, browser) = flows.Start(setup, isTry ? context.User.Identity!.Name : null);
        var cookie = CookieFor(context.Request);
        cookie.HttpOnly = true;
        cookie.MaxAge = CompanyFlows.Life;
        cookie.IsEssential = true;
        context.Response.Cookies.Append(CompanyFlows.Cookie, browser, cookie);
        return Results.Redirect(url);
    }

    private static async Task<IResult> ComeBack(HttpContext context, CompanyStep step) => Results.Redirect(await step.ComeBack(context));

    private static async Task<IResult> PickUp(HttpContext context, CompanyStep step, CompanyForm form) =>
        Access.Refuse(context) ?? await step.PickUp(context, form);
}
