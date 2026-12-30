using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace RabbidLab.Server;

/// <summary>somebody whose password was right, their session starts out as this</summary>
internal sealed record SignedIn(string Source, string Username, string Name, string Stamp)
{
    /// <summary>the domain, or this computer for a Windows account</summary>
    public string? Domain { get; init; }

    /// <summary>the domain controller that checked the password</summary>
    public string? Server { get; init; }

    /// <summary>only the ones some role uses</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>microsoft or google, when that's how they came in</summary>
    public string? Company { get; init; }

    /// <summary>when the password was set, that's how we notice a new one</summary>
    public long? PasswordSet { get; init; }

    public ClaimsPrincipal ToPrincipal()
    {
        List<Claim> claims =
        [
            new(ClaimTypes.Name, Username),
            new("name", Name),
            new("source", Source),
            new("stamp", Stamp),
        ];
        if (PasswordSet is { } set)
        {
            claims.Add(new Claim(AccountChecks.PasswordClaim, set.ToString(CultureInfo.InvariantCulture)));
        }

        if (Domain is not null)
        {
            claims.Add(new Claim("domain", Domain));
        }

        if (Server is not null)
        {
            claims.Add(new Claim("server", Server));
        }

        claims.AddRange(Groups.Select(group => new Claim("group", group)));
        if (Company is not null)
        {
            claims.Add(new Claim(CompanySignIn.Via, Company));
        }

        return NewPrincipal(claims);
    }

    public static ClaimsPrincipal NewPrincipal(IEnumerable<Claim> claims) =>
        new(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
}
