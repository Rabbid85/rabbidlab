using System.Globalization;
using System.Security.Claims;

namespace RabbidLab.Server;

/// <summary>asks AD or Windows about everybody signed in, every few minutes. When nobody answers their session goes on</summary>
public sealed class AccountChecks(
    IDirectory directory,
    IWindowsAccounts windows,
    IDomainFinder finder,
    Accounts accounts,
    Roles roles,
    SignInLocks locks,
    TimeProvider clock)
{
    /// <summary>when the password was set, a different one now means it was changed</summary>
    public const string PasswordClaim = "pwd";

    private const int Most = 2000;

    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private static readonly Verdict Fine = new(null, null);

    private readonly Lock gate = new();
    private readonly Dictionary<string, (DateTimeOffset At, Task<Reading?> Answer)> known = [];

    /// <summary>Problem ends the session, Groups are the new ones when they changed</summary>
    public sealed record Verdict(string? Problem, IReadOnlyList<string>? Groups);

    public async Task<Verdict> Check(ClaimsPrincipal principal, CancellationToken stop)
    {
        var who = Who.Of(principal);
        if (who.Source is not (SignIn.Directory or SignIn.Windows))
        {
            return Fine;
        }

        try
        {
            var reading = await Ask(principal, who).WaitAsync(Wait, stop);
            return reading is null ? Fine : Judge(principal, who, reading);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            return Fine;
        }
    }

    // one question for all their requests, and it's asked again after five minutes
    private Task<Reading?> Ask(ClaimsPrincipal principal, Who who)
    {
        IReadOnlyList<string> groups = who.Source == SignIn.Directory ? roles.Groups() : [];
        string[] parts = [who.Source, who.Username, who.Domain ?? "", .. groups.Order(StringComparer.OrdinalIgnoreCase)];
        var key = string.Join('\n', parts).ToLowerInvariant();
        var now = clock.GetUtcNow();
        lock (gate)
        {
            if (known.TryGetValue(key, out var last) && now - last.At < Every)
            {
                return last.Answer;
            }

            if (known.Count >= Most)
            {
                DropOld(now);
            }

            var answer = Task.Run(() => Read(principal, who, groups));
            known[key] = (now, answer);
            return answer;
        }
    }

    private void DropOld(DateTimeOffset now)
    {
        foreach (var (key, last) in known)
        {
            if (now - last.At >= Every)
            {
                known.Remove(key);
            }
        }
    }

    private async Task<Reading?> Read(ClaimsPrincipal principal, Who who, IReadOnlyList<string> groups)
    {
        using var limit = new CancellationTokenSource(Wait);
        try
        {
            return who.Source == SignIn.Windows
                ? await ReadWindows(principal, limit.Token)
                : await ReadDomain(principal, who, groups, limit.Token);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // couldn't ask, that's not their fault
            return null;
        }
    }

    private async Task<Reading?> ReadWindows(ClaimsPrincipal principal, CancellationToken stop) =>
        await windows.Recheck(principal.FindFirstValue("name") ?? "", stop) is { } account
            ? new Reading(account.Found, account.Enabled, account.Admin, account.PasswordSet, null)
            : null;

    private async Task<Reading?> ReadDomain(ClaimsPrincipal principal, Who who, IReadOnlyList<string> groups, CancellationToken stop)
    {
        if ((who.Domain ?? accounts.Directory?.Domain) is not { } domain)
        {
            return null;
        }

        var name = SignInDomains.AccountOf(who.Username, domain);
        var host = await finder.Host(domain, principal.FindFirstValue("server"), stop);
        return await directory.Recheck(domain, host, name, groups, stop) is { } account
            ? new Reading(account.Found, account.Enabled, true, account.PasswordSet, account.Groups)
            : null;
    }

    private Verdict Judge(ClaimsPrincipal principal, Who who, Reading reading)
    {
        if (!reading.IsFound)
        {
            return End($"The account no longer exists in {(who.Source == SignIn.Windows ? Environment.MachineName : who.Domain)}.");
        }

        if (!reading.IsEnabled)
        {
            return End("The account was disabled.");
        }

        if (!reading.IsAdmin)
        {
            return End($"The account is no longer a member of the Administrators group on {Environment.MachineName}.");
        }

        if (IsPasswordNew(principal, reading))
        {
            // whoever changed it may not be who used those browsers
            locks.ForgetBrowsers(SignInLocks.Key(who.Source, who.Username));
            return End("The account's password was changed or reset.");
        }

        if (reading.Groups is not { } groups)
        {
            return Fine;
        }

        if (!roles.CanSignIn(who with { Groups = groups }))
        {
            return End($"The account is no longer assigned to any {Product.Title} role.");
        }

        return who.Groups.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(groups) ? Fine : new Verdict(null, groups);
    }

    private static Verdict End(string problem) => new(problem, null);

    private static bool IsPasswordNew(ClaimsPrincipal principal, Reading reading) =>
        principal.FindFirstValue(PasswordClaim) is { } before
        && reading.PasswordSet is { } set
        && set.ToString(CultureInfo.InvariantCulture) != before;

    private sealed record Reading(bool IsFound, bool IsEnabled, bool IsAdmin, long? PasswordSet, IReadOnlyList<string>? Groups);
}
