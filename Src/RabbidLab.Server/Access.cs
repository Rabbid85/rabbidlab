namespace RabbidLab.Server;

/// <summary>what an endpoint asks before it does anything</summary>
public static class Access
{
    /// <summary>every change from our own page has it, another site can't add it</summary>
    public const string Header = "X-Rabbid-Lab";

    /// <summary>for a change anybody signed in may make, null when it's fine</summary>
    public static IResult? Refuse(HttpContext context) =>
        context.Request.Headers.ContainsKey(Header)
            ? null
            : Forbidden($"This change must be made from the {Product.Title} console (the {Header} header is missing).");

    /// <summary>one of their roles allows it</summary>
    public static bool Can(HttpContext context, string permission) =>
        context.RequestServices.GetRequiredService<Roles>().Can(context.User, permission);

    /// <summary>for a change that takes a permission, null when it's fine</summary>
    public static IResult? RefuseUnless(HttpContext context, string permission)
    {
        if (Refuse(context) is { } refused)
        {
            return refused;
        }

        return Can(context, permission) ? null : NotAllowed();
    }

    public static IResult NotAllowed() => Forbidden("Access denied. Your roles do not allow this action.");

    /// <summary>a 403 that says why</summary>
    public static IResult Forbidden(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status403Forbidden);

    /// <summary>a 429 that says why</summary>
    public static IResult TooMany(string? error) => Results.Json(new { error }, statusCode: StatusCodes.Status429TooManyRequests);
}
