using System.Security.Claims;

namespace RabbidLab.Server;

/// <summary>Who an administrator previews the console as: a role (together with User), or one person.</summary>
public sealed record Seen(string? Role, Who? Person);

/// <summary>Preview as: an administrator's page asks for everything as a role or a person has it. Each request names them in a header, and from there on every check goes by their roles (Roles.Mine).
/// The administrator stays who is signed in: what is done is logged under their name, and what is personal to the other one is neither shown nor changed.</summary>
public static class Previews
{
    public const string Header = "X-Rabbid-Lab-Preview";
    private const string Role = "preview-role";
    private const string Source = "preview-source";
    private const string Username = "preview-username";
    private const string Domain = "preview-domain";
    private const string Group = "preview-group";

    public static void UsePreviews(this WebApplication app) => app.Use(async (context, next) =>
    {
        var path = context.Request.Path;
        if (context.Request.Headers[Header].ToString() is not { Length: > 0 } asked || context.User.Identity?.IsAuthenticated != true
            || !path.StartsWithSegments("/api") || path == "/api/preview" || path == "/api/signout")
        {
            await next(context);
            return;
        }
        var roles = context.RequestServices.GetRequiredService<Roles>();
        // Not an administrator any more, or the role or person is gone: the page starts again as itself.
        if (!roles.IsAdmin(Who.Self(context.User)) || roles.Seen(Uri.UnescapeDataString(asked)) is not { } seen)
        {
            context.Response.Headers[Header] = "ended";
            await Results.Json(new { error = "The preview has ended." }, statusCode: StatusCodes.Status409Conflict).ExecuteAsync(context);
            return;
        }
        if (HttpMethods.IsPost(context.Request.Method) && Personal(path))
        {
            await Refused().ExecuteAsync(context);
            return;
        }
        context.User = As(context.User, seen);
        await next(context);
    });

    public static IResult Refused() => Results.Json(new { error = "This is personal and cannot be changed in a preview." }, statusCode: StatusCodes.Status403Forbidden);

    // A person's own things: their account, shortcuts, note, and how they keep Links.
    private static bool Personal(PathString path) =>
        (path.StartsWithSegments("/api/me") && !path.StartsWithSegments("/api/me/dashboard")) || path == "/api/me/dashboard/note" || path == "/api/me/dashboard/shown"
        || path == "/api/mfa/setup" || path == "/api/mfa/on" || path == "/api/mfa/off" || path == "/api/links/hide" || path == "/api/links/layout"
        || (path.StartsWithSegments("/api/links") && path.Value!.EndsWith("/opened", StringComparison.OrdinalIgnoreCase));

    // A new principal: the session's own is what its cookie is renewed from.
    private static ClaimsPrincipal As(ClaimsPrincipal me, Seen seen)
    {
        List<Claim> claims = [];
        if (seen.Person is { } p)
        {
            claims.AddRange([new(Source, p.Source), new(Username, p.Username), .. p.Groups.Select(g => new Claim(Group, g))]);
            if (p.Domain is { } domain)
            {
                claims.Add(new(Domain, domain));
            }
        }
        else
        {
            claims.Add(new(Role, seen.Role!));
        }
        return new([.. me.Identities, new ClaimsIdentity(claims)]);
    }

    /// <summary>Who this request previews as, or null outside a preview.</summary>
    public static Seen? Of(ClaimsPrincipal p) =>
        p.FindFirstValue(Role) is { } role ? new(role, null)
        : p.FindFirstValue(Source) is { } source ? new(null, new(source, p.FindFirstValue(Username) ?? "", p.FindFirstValue(Domain), [.. p.FindAll(Group).Select(c => c.Value)]))
        : null;

    public static void MapPreviews(this WebApplication app) =>
        // Whom an administrator can preview as. Answered as the administrator, also in a preview, to go from one to another.
        app.MapGet("/api/preview", (HttpContext context, Roles roles, Accounts accounts) =>
            roles.IsAdmin(Who.Self(context.User)) ? Results.Ok(roles.Seeable(accounts.List().Select(a => a.Username), Who.Self(context.User))) : Access.NotAllowed());
}
