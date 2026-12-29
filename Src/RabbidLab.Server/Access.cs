namespace RabbidLab.Server;

/// <summary>Changes must come from Rabbid Lab's own page: they carry the X-Rabbid-Lab header, which another site can't add. Permissions come from roles (Roles.cs). Sign-in is SignIn.cs.</summary>
public static class Access
{
    public const string Header = "X-Rabbid-Lab";

    /// <summary>Why a change isn't allowed (the answer to send), or null when it is.</summary>
    public static IResult? Refuse(HttpContext context) =>
        context.Request.Headers.ContainsKey(Header) ? null
            : Access.Forbidden($"This change must be made from the {Product.Title} console (the {Header} header is missing).");

    /// <summary>Whether the person asking has a role that allows this.</summary>
    public static bool Can(HttpContext context, string permission) => context.RequestServices.GetRequiredService<Roles>().Can(context.User, permission);

    /// <summary>Like Refuse, and also refused when no role of theirs allows it.</summary>
    public static IResult? RefuseUnless(HttpContext context, string permission) => Refuse(context) ?? (Can(context, permission) ? null : NotAllowed());

    public static IResult NotAllowed() => Forbidden("Access denied. Your roles do not allow this action.");

    /// <summary>a 403 that says why</summary>
    public static IResult Forbidden(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status403Forbidden);
}
