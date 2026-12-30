namespace RabbidLab.Server;

/// <summary>an AD user the way the rules see them. Groups are the DNs of the ones they're in directly</summary>
public sealed record AppUser(
    string Username,
    string Name,
    string Email,
    bool Enabled,
    IReadOnlySet<string> Groups,
    string First,
    string Last);

/// <summary>which account of an app belongs to which AD user</summary>
public sealed class AppMatches
{
    private readonly Dictionary<string, string> userOf = [];
    private readonly Dictionary<string, AppAccount> accountOf = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> claims = [];
    private readonly HashSet<string> tornUsers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>by hand first, then by email or username. two accounts for one person means neither, until somebody picks one</summary>
    public AppMatches(ConnectedApp app, IReadOnlyList<AppUser> users)
    {
        var isByUsername = app.Match == "username";
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in users)
        {
            known.Add(user.Username);
            byKey.TryAdd(isByUsername ? user.Username : user.Email, user.Username);
        }

        foreach (var account in app.Accounts)
        {
            if (Claimed(account) is { } username)
            {
                Claim(account, username);
            }
        }

        string? Claimed(AppAccount account)
        {
            if (account.Pick is { } pick)
            {
                return known.Contains(pick) ? pick : null;
            }

            var key = isByUsername ? account.Login : account.Email;
            return app.Match == "hand" || key.Length == 0 ? null : byKey.GetValueOrDefault(key);
        }
    }

    /// <summary>by account id</summary>
    public string? UserOf(string account) => userOf.GetValueOrDefault(account);

    public AppAccount? AccountOf(string username) => accountOf.GetValueOrDefault(username);

    /// <summary>the user an account would have if another one did not claim them too</summary>
    public string? ClaimOf(string account) => claims.GetValueOrDefault(account);

    /// <summary>whether two accounts claim this user</summary>
    public bool IsTorn(string username) => tornUsers.Contains(username);

    /// <summary>matched, np for not a person, torn when another account claims the same user, or none</summary>
    public string StateOf(AppAccount account)
    {
        if (userOf.ContainsKey(account.Id))
        {
            return "matched";
        }

        if (account.Pick == AppAccount.NotAPerson)
        {
            return "np";
        }

        return claims.ContainsKey(account.Id) ? "torn" : "none";
    }

    private void Claim(AppAccount account, string username)
    {
        if (tornUsers.Contains(username))
        {
            claims[account.Id] = username;
        }
        else if (accountOf.Remove(username, out var other))
        {
            tornUsers.Add(username);
            claims[other.Id] = username;
            claims[account.Id] = username;
            userOf.Remove(other.Id);
        }
        else
        {
            accountOf[username] = account;
            userOf[account.Id] = username;
        }
    }
}
