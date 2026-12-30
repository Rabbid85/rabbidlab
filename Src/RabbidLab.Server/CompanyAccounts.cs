namespace RabbidLab.Server;

/// <summary>the AD account behind a company account, or a Problem. Link is a Google account we haven't seen before</summary>
public sealed record CompanyMatch(DirectoryUser? User, string Host, string? Problem = null, string? Link = null);

/// <summary>finds who somebody from Microsoft or Google is in AD</summary>
public sealed class CompanyAccounts(CompanySignIn company, Roles roles, IDirectory directory, IDomainFinder finder)
{
    public async Task<CompanyMatch> Find(CompanySetup setup, CompanyClaims claims, DirectorySignIn setUp, CancellationToken stop)
    {
        var host = await finder.Host(setUp.Domain, setUp.Server, stop);
        var email = claims.Email ?? "That account";
        var ask = new Question(setUp.Domain, host, email, stop);
        var match = setup.Kind == CompanySignIn.Microsoft
            ? await FindSynced(ask, claims.Sid)
            : await FindGoogle(ask, claims);
        if (match.User is not { } user || roles.CanSignIn(new Who(SignIn.Directory, user.Username, setUp.Domain, user.Groups)))
        {
            return match;
        }

        var word = CompanySignIn.Word(setup.Kind);
        var problem = $"{word} signed you in as {email}, but {user.Username} has no role in {Product.Title}. Ask your administrator.";
        return new CompanyMatch(user, host, problem);
    }

    // only by the SID it was synced from, anybody can call themselves something at Microsoft
    private async Task<CompanyMatch> FindSynced(Question ask, string? sid)
    {
        if (sid is null)
        {
            return ask.No(
                $"{ask.Email} is not synced from Active Directory, or the app does not send onprem_sid. "
                + $"Only accounts synced from {ask.Domain} can sign in with Microsoft 365.");
        }

        return await Match(ask, "sid", sid) is { } user
            ? new CompanyMatch(user, ask.Host)
            : ask.No($"{ask.Email} has no account in {ask.Domain} that is turned on.");
    }

    // by email only the first time, after that a changed email can't make it somebody else's
    private async Task<CompanyMatch> FindGoogle(Question ask, CompanyClaims claims)
    {
        var subject = claims.Subject ?? throw new CompanyProblem("Google sent no account ID.");
        if (company.LinkedTo(subject) is { } linked)
        {
            return await Match(ask, "account", linked) is { } known
                ? new CompanyMatch(known, ask.Host)
                : ask.No($"{ask.Email} signs in as {linked}, which is no longer turned on in {ask.Domain}.");
        }

        if (await Match(ask, "email", claims.Mail ?? "") is not { } user)
        {
            return ask.No($"No account in {ask.Domain} that is turned on has the email {ask.Email}.");
        }

        return company.IsLinkedToAnother(user.Username, subject)
            ? ask.No($"{user.Username} already signs in with another Google account.")
            : new CompanyMatch(user, ask.Host, Link: subject);
    }

    private Task<DirectoryUser?> Match(Question ask, string by, string value) =>
        directory.Match(ask.Domain, ask.Host, by, value, roles.Groups(), ask.Stop);

    /// <summary>who we're looking for, and where</summary>
    private sealed record Question(string Domain, string Host, string Email, CancellationToken Stop)
    {
        public CompanyMatch No(string problem) => new(null, Host, problem);
    }
}
