using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>clients sign in on every request with Authorization: RabbidLab-Client id:secret</summary>
public static class ClientAuth
{
    private const string Scheme = "RabbidLab-Client ";

    public static (string Id, string Secret)? Credentials(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return null;
        }

        var parts = header[Scheme.Length..].Split(':', 2);
        return parts.Length == 2 ? (parts[0], parts[1]) : null;
    }

    /// <summary>null when we don't know it. It can still be waiting for approval</summary>
    public static Client? Caller(HttpContext context, Clients clients) =>
        Credentials(context) is var (id, secret) ? clients.Verify(id, secret) : null;

    /// <summary>the client joins again when it gets this</summary>
    public static IResult Unknown() => Results.Json(
        new { error = $"This computer is not registered with {Product.Title}. The client will reconnect automatically." },
        statusCode: StatusCodes.Status401Unauthorized);

    public static IResult Pending() => Access.Forbidden("This computer is pending approval.");
}
