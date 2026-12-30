using System.Security.Claims;

namespace RabbidLab.Server;

/// <summary>who an administrator previews as, a role or one person</summary>
public sealed record Seen(string? Role, Who? Person);

/// <summary>an administrator's page as somebody else has it. Every request says who in a header, and every check goes by their roles. The log still has the administrator's name</summary>
public static class Previews
{
    public const string Header = "X-Rabbid-Lab-Preview";

    private const string Role = "preview-role";
    private const string Source = "preview-source";
    private const string Username = "preview-username";
    private const string Domain = "preview-domain";
    private const string Group = "preview-group";

    // someone's own things, on top of everything under /api/me
    private static readonly string[] PersonalPaths =
    [
        "/api/me/dashboard/note",
        "/api/me/dashboard/shown",
        "/api/mfa/setup",
        "/api/mfa/on",
        "/api/mfa/off",
        "/api/links/hide",
        "/api/links/layout",
    ];

    public static void UsePreviews(this WebApplication app) => app.Use(Preview);

    public static void MapPreviews(this WebApplication app) => app.MapGet("/api/preview", ListWho);

    public static IResult Refused() => Access.Forbidden("This is personal and cannot be changed in a preview.");

    /// <summary>null outside a preview</summary>
    public static Seen? Of(ClaimsPrincipal user)
    {
        if (user.FindFirstValue(Role) is { } role)
        {
            return new Seen(role, null);
        }

        if (user.FindFirstValue(Source) is not { } source)
        {
            return null;
        }

        List<string> groups = [.. user.FindAll(Group).Select(claim => claim.Value)];
        return new Seen(null, new Who(source, user.FindFirstValue(Username) ?? "", user.FindFirstValue(Domain), groups));
    }

    private static async Task Preview(HttpContext context, RequestDelegate next)
    {
        var asked = context.Request.Headers[Header].ToString();
        if (asked.Length == 0 || context.User.Identity?.IsAuthenticated != true || !CanPreview(context.Request.Path))
        {
            await next(context);
            return;
        }

        // no administrator any more, or the role or person is gone. The page starts over as itself
        var roles = context.RequestServices.GetRequiredService<Roles>();
        if (!roles.IsAdmin(Who.Self(context.User)) || roles.Seen(Uri.UnescapeDataString(asked)) is not { } seen)
        {
            context.Response.Headers[Header] = "ended";
            var ended = Results.Json(new { error = "The preview has ended." }, statusCode: StatusCodes.Status409Conflict);
            await ended.ExecuteAsync(context);
            return;
        }

        if (HttpMethods.IsPost(context.Request.Method) && IsPersonal(context.Request.Path))
        {
            await Refused().ExecuteAsync(context);
            return;
        }

        context.User = As(context.User, seen);
        await next(context);
    }

    // the last two are always the administrator's own, or there's no way out of a preview
    private static bool CanPreview(PathString path) => path.StartsWithSegments("/api") && path != "/api/preview" && path != "/api/signout";

    private static bool IsPersonal(PathString path)
    {
        if (PersonalPaths.Any(personal => path == personal))
        {
            return true;
        }

        if (path.StartsWithSegments("/api/me"))
        {
            return !path.StartsWithSegments("/api/me/dashboard");
        }

        return path.StartsWithSegments("/api/links") && path.Value!.EndsWith("/opened", StringComparison.OrdinalIgnoreCase);
    }

    // a new principal, the session's own one is what its cookie gets renewed from
    private static ClaimsPrincipal As(ClaimsPrincipal administrator, Seen seen) =>
        new([.. administrator.Identities, new ClaimsIdentity(ClaimsOf(seen))]);

    private static List<Claim> ClaimsOf(Seen seen)
    {
        if (seen.Person is not { } person)
        {
            return [new Claim(Role, seen.Role!)];
        }

        List<Claim> claims = [new(Source, person.Source), new(Username, person.Username)];
        claims.AddRange(person.Groups.Select(group => new Claim(Group, group)));
        if (person.Domain is { } domain)
        {
            claims.Add(new Claim(Domain, domain));
        }

        return claims;
    }

    // answered as the administrator in a preview too, to go from one straight to another
    private static IResult ListWho(HttpContext context, Roles roles, Accounts accounts)
    {
        var self = Who.Self(context.User);
        return roles.IsAdmin(self)
            ? Results.Ok(roles.Seeable(accounts.List().Select(account => account.Username), self))
            : Access.NotAllowed();
    }
}
