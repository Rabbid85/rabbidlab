using System.Security.Claims;

namespace RabbidLab.Server;

/// <summary>Code with an authenticator app, Password for whoever has none</summary>
public sealed record ConfirmForm(string? Code = null, string? Password = null);

/// <summary>Confirm it's you: anything that runs on other computers asks for a code first, and then not again for ten minutes</summary>
public sealed class Confirmations(
    TimeProvider clock,
    Mfa mfa,
    Accounts accounts,
    IWindowsAccounts windows,
    IDirectory directory,
    IDomainFinder finder,
    Roles roles)
{
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(10);

    private const string SessionEnded = "Your session has ended. Sign in again, then try again.";
    private const string WrongPassword = "The password is incorrect.";

    private readonly Limiter limiter = new(5, clock);
    private readonly Lock gate = new();
    private readonly Dictionary<string, DateTimeOffset> confirmed = [];

    /// <summary>code or password, that's what the page asks for</summary>
    public string Method(ClaimsPrincipal user) => mfa.Has(Who.Of(user)) ? "code" : "password";

    /// <summary>null when this session hasn't confirmed, or not lately</summary>
    public DateTimeOffset? Until(HttpContext context)
    {
        if (Sessions.Current(context) is not { } session)
        {
            return null;
        }

        lock (gate)
        {
            return confirmed.TryGetValue(session, out var until) && until > clock.GetUtcNow() ? until : null;
        }
    }

    /// <summary>null when it may go on, otherwise the page asks and sends it again</summary>
    public IResult? Refuse(HttpContext context) =>
        Until(context) is not null
            ? null
            : Results.Json(
                new { error = "Verify your identity to continue.", confirm = Method(context.User) },
                statusCode: StatusCodes.Status403Forbidden);

    /// <summary>null when it's them</summary>
    public async Task<string?> Confirm(HttpContext context, string? code, string? password, CancellationToken stop)
    {
        if (Sessions.Current(context) is not { } session)
        {
            return SessionEnded;
        }

        var who = Who.Of(context.User);
        var problem = mfa.Has(who) ? CheckCode(who, code) : await CheckPassword(context.User, who, password ?? "", stop);
        if (problem is null)
        {
            Keep(session);
        }

        return problem;
    }

    private void Keep(string session)
    {
        var now = clock.GetUtcNow();
        lock (gate)
        {
            foreach (var (old, until) in confirmed)
            {
                if (until < now)
                {
                    confirmed.Remove(old);
                }
            }

            confirmed[session] = now + Life;
        }
    }

    private string? CheckCode(Who who, string? code) =>
        mfa.Check(who, code) switch
        {
            MfaAnswer.Wait => MfaApi.TooMany,
            MfaAnswer.Wrong => MfaApi.WrongCode,
            _ => null,
        };

    private async Task<string?> CheckPassword(ClaimsPrincipal user, Who who, string password, CancellationToken stop)
    {
        var key = $"{who.Source}\n{who.Username}".ToLowerInvariant();
        if (!limiter.Take(key))
        {
            return "Too many incorrect passwords. Wait a few minutes, then try again.";
        }

        if (await PasswordProblem(user, who, password, stop) is { } problem)
        {
            return problem;
        }

        limiter.GiveBack(key);
        return null;
    }

    // wherever they signed in, that's who gets asked
    private async Task<string?> PasswordProblem(ClaimsPrincipal user, Who who, string password, CancellationToken stop)
    {
        if (password.Length == 0)
        {
            return "Enter your password.";
        }

        if (who.Source == SignIn.Local)
        {
            return accounts.Check(who.Username, password) is null ? WrongPassword : null;
        }

        if (who.Source == SignIn.Windows)
        {
            var name = user.FindFirstValue("name") ?? "";
            return await windows.Administrator(name, password, stop) is null ? WrongPassword : null;
        }

        if ((who.Domain ?? accounts.Directory?.Domain) is not { } domain)
        {
            return SessionEnded;
        }

        try
        {
            var host = await finder.Host(domain, user.FindFirstValue("server"), stop);
            var account = SignInDomains.AccountOf(who.Username, domain);
            return await directory.SignIn(domain, host, roles.Groups(), account, password, stop) is null ? WrongPassword : null;
        }
        catch (DirectoryProblem e)
        {
            return $"Could not verify your password with {domain}: {e.Message}";
        }
    }
}
