using System.Security.Claims;

namespace RabbidLab.Server;

/// <summary>who is asking: how they signed in, their name and the groups that are in roles</summary>
public sealed record Who(string Source, string Username, string? Domain, IReadOnlyCollection<string> Groups)
{
    /// <summary>whose roles count instead, while an administrator previews (Previews.cs)</summary>
    public Seen? As { get; init; }

    public static Who Of(ClaimsPrincipal user) => Self(user) with { As = Previews.Of(user) };

    public static Who Of(Session session) => new(session.Source, session.Username, session.Domain, session.Groups);

    public static Who Of(Person person) => new(person.Source, person.Username, person.Domain, person.Groups);

    /// <summary>the person signed in, whoever they preview as</summary>
    public static Who Self(ClaimsPrincipal user) => new(
        user.FindFirstValue("source") ?? "",
        user.Identity?.Name ?? "",
        user.FindFirstValue("domain"),
        [.. user.FindAll("group").Select(claim => claim.Value)]);
}
