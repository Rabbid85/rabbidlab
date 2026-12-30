using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>what every request goes through before it gets to its endpoint. The order matters</summary>
public static class ServerPipeline
{
    private const string ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; font-src 'self'; "
        + "connect-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";

    public static void UsePipeline(this WebApplication app, Redirect.Plan? redirect)
    {
        // before anything looks at the address or the scheme
        app.UseForwardedHeaders();
        app.UseRedirectPort(redirect);
        app.Use(AddHeaders);
        app.UseSignIn();
        app.UsePreviews();
        app.Use(HideComputers);
        app.Use(NoteWork);
        if (Product.Dev)
        {
            app.Use(UseDevIcons);
        }

        app.UsePageFiles();
    }

    private static Task AddHeaders(HttpContext context, RequestDelegate next)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers["Referrer-Policy"] = "same-origin";
        headers.XContentTypeOptions = "nosniff";
        if (SignIn.Hsts(context.Request))
        {
            headers.StrictTransportSecurity = "max-age=31536000";
        }

        if (context.Request.Path.StartsWithSegments("/api"))
        {
            headers.CacheControl = "no-store";
        }

        return next(context);
    }

    // a computer in a group somebody has no level in is answered as if it didn't exist
    private static Task HideComputers(HttpContext context, RequestDelegate next) =>
        DeviceGroups.Hidden(context) ? DeviceGroups.Gone().ExecuteAsync(context) : next(context);

    // an update waits while somebody is working
    private static Task NoteWork(HttpContext context, RequestDelegate next)
    {
        if (SignIn.Working(context))
        {
            context.RequestServices.GetRequiredService<UpdateEngine>().InUse();
        }

        return next(context);
    }

    // the DEV icon and tag, in the release edition.css is empty
    private static Task UseDevIcons(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path;
        if (path == "/favicon.svg")
        {
            context.Request.Path = "/favicon-dev.svg";
        }
        else if (path == "/Assets/edition.css")
        {
            context.Request.Path = "/Assets/edition-dev.css";
        }

        return next(context);
    }
}
