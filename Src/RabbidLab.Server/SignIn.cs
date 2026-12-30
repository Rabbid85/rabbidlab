using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace RabbidLab.Server;

/// <summary>signing in with a local, Windows or domain account, signin.html is the page</summary>
public static partial class SignIn
{
    public const int MaxUsername = 256;
    public const string Local = "local";
    public const string Directory = "ad";

    /// <summary>an administrator of this computer, with its own Windows account</summary>
    public const string Windows = "windows";

    /// <summary>goes in the log instead of a name we don't know, people type their password in the wrong box</summary>
    public const string Unknown = "Unknown user";

    /// <summary>what the mfa claim says when somebody skipped it</summary>
    public const string Skipped = "skipped";

    // release and dev both run on localhost, and browsers don't keep cookies apart by port
    public static readonly string Cookie = Product.Dev ? "rabbidlab-dev" : "rabbidlab";

    // a browser that signed in before, its wrong passwords get a count of their own
    public static readonly string Known = $"{Cookie}-known";

    // an open console asks something every minute, so this ends soon after its last page closes
    public static readonly TimeSpan Session = TimeSpan.FromMinutes(5);

    // domain and Windows accounts sign in again after this, whatever happened to them by then counts
    public static readonly TimeSpan Longest = TimeSpan.FromDays(7);

    public static void AddSignIn(this IServiceCollection services)
    {
        services.AddSingleton<Accounts>();
        services.AddSingleton<Roles>();
        services.AddSingleton<SignInLimiter>();
        services.AddSingleton<SignInLocks>();
        services.AddSingleton<SignInFlood>();
        services.AddSingleton<Mfa>();
        services.AddSingleton<PendingSignIns>();
        services.AddSingleton<SetupCode>();
        services.AddSingleton<RiskNotice>();
        services.AddSingleton<AccountChecks>();
        services.AddSingleton<IDirectory, ActiveDirectory>();
        services.AddSingleton<IWindowsAccounts, WindowsAccounts>();
        services.AddMemoryCache();
        services.AddSingleton<IDomainFinder, DomainFinder>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<Sessions>();
        services.AddSingleton<SessionChecks>();
        services.AddSingleton<Confirmations>();
        services.AddSingleton<SignInDomains>();
        services.AddSingleton<SignInSteps>();
        services.AddSingleton<PasswordStep>();
        services.AddSingleton<CodeStep>();

        // the cookie only has the session's id in it, everything else stays here
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<Sessions>((options, sessions) => options.SessionStore = sessions);
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.Cookie.Name = Cookie;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = Session;
            options.SlidingExpiration = true;
            options.Events.OnValidatePrincipal = context =>
                context.HttpContext.RequestServices.GetRequiredService<SessionChecks>().Check(context);
        });
    }

    /// <summary>dev only, and only while the setting allows it</summary>
    public static bool MaySkipMfa(HttpContext context) =>
        SkipsMfa(Product.Dev, context.RequestServices.GetRequiredService<SettingsStore>().Current.DevSkipMfa);

    public static bool SkipsMfa(bool dev, bool allowed) => dev && allowed;

    /// <summary>30 minutes, 1 hour, 4 hours</summary>
    public static string IdleWords(int minutes)
    {
        if (minutes % 60 != 0)
        {
            return $"{minutes} minutes";
        }

        return minutes == 60 ? "1 hour" : $"{minutes / 60} hours";
    }

    /// <summary>who is signed in and what they may do, the way the page wants it</summary>
    internal static object Describe(ClaimsPrincipal principal, Roles roles)
    {
        var who = Who.Of(principal);
        var allowed = roles.Allowed(who);
        return new
        {
            username = principal.Identity?.Name,
            name = PersonName.Shown(principal.FindFirstValue("name") ?? ""),
            source = principal.FindFirstValue("source"),
            domain = principal.FindFirstValue("domain"),
            server = principal.FindFirstValue("server"),
            roles = Roles.Brief(roles.Of(who)),
            preview = DescribePreview(who, roles),
            previews = roles.IsAdmin(who),
            can = allowed.Order(),

            // they only see part of AD, so the pages about the whole domain aren't theirs
            adScoped = allowed.Contains(Permissions.AdView) && roles.Reach(who, Permissions.AdView) is not null,
        };
    }

    private static object? DescribePreview(Who who, Roles roles)
    {
        if (who.As is not { } seen)
        {
            return null;
        }

        var (name, role) = roles.NameOf(seen);
        return new { role = seen.Role, name, title = role };
    }
}
