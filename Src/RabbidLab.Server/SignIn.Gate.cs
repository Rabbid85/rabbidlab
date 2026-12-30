using Microsoft.AspNetCore.Http.Features;

namespace RabbidLab.Server;

/// <summary>the gate: nobody gets past it without signing in, except to the few paths that have to be open</summary>
public static partial class SignIn
{
    private const int FormBytes = 64 * 1024;
    private const int ClientBytes = 2 * 1024 * 1024;

    // the pictures come as base64, plus some room for the text
    private const long HelpBytes = HelpRequests.MostPictures * (long) HelpRequests.PictureBytes * 4 / 3 + 1024 * 1024;

    // the client's own, it brings its id and secret. They never count as somebody working either
    private static readonly HashSet<string> ClientPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/clients/join",
        "/api/clients/checkin",
        "/api/clients/vouch",
        "/api/clients/next",
        "/api/clients/done",
        "/api/clients/bye",
        "/api/clients/inventory",
        "/api/clients/inventory/same",
        "/api/clients/download",
        "/api/clients/jobs/take",
        "/api/clients/jobs/done",
        "/api/clients/help",
        "/api/clients/lab-icon",
        "/api/clients/seen",
        "/api/clients/session",
    };

    // an open page asks these on a timer
    private static readonly HashSet<string> Polled = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/update",
        "/api/clients",
        "/api/clients/here",
        "/api/sessions",
        "/api/links/states",
    };

    public static void UseSignIn(this WebApplication app)
    {
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            if (Refuse(context) is { } refused)
            {
                await refused.ExecuteAsync(context);
                return;
            }

            await next(context);
        });
    }

    public static bool ForClients(PathString path) => ClientPaths.Contains(path.Value ?? "");

    /// <summary>somebody is doing something, so an update waits. A page left open asking on its timer isn't that</summary>
    public static bool Working(HttpContext context)
    {
        var path = context.Request.Path;
        if (!IsSignedIn(context) || !path.StartsWithSegments("/api") || ForClients(path))
        {
            return false;
        }

        if (path.StartsWithSegments("/api/update/watch") || path.StartsWithSegments(BootApi.Start) || path == "/api/health")
        {
            return false;
        }

        return !HttpMethods.IsGet(context.Request.Method) || !Polled.Contains(path.Value ?? "");
    }

    /// <summary>only on 443 and by name, on any other port the browser would upgrade http://name to a 443 where nobody answers</summary>
    public static bool Hsts(HttpRequest request)
    {
        var host = request.Host.Host;
        return request.IsHttps
            && request.Host.Port is null or 443
            && Uri.CheckHostName(host) == UriHostNameType.Dns
            && !AtServer.IsLocalhost(host);
    }

    private static bool IsSignedIn(HttpContext context) => context.User.Identity?.IsAuthenticated == true;

    // null when it may go on. The order matters, a flood gets its answer before anything is read
    private static IResult? Refuse(HttpContext context)
    {
        var path = context.Request.Path;
        var isPost = HttpMethods.IsPost(context.Request.Method);
        var isSigning = isPost && (path.StartsWithSegments("/api/signin") || path.StartsWithSegments("/api/setup"));
        if (isSigning && IsFlooding(context))
        {
            context.Response.Headers.RetryAfter = "60";
            return Results.Json(
                new { error = "Too many sign-in requests from this computer. Wait a minute, then try again.", wait = 60 },
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var isSignedIn = IsSignedIn(context);
        var isOpen = !isSignedIn && IsOpen(path);
        if (isOpen && IsTooBig(context))
        {
            return Results.Json(new { error = "The request is too large." }, statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        // a session over plain http is turned away in SessionChecks
        var takesPassword = isSigning || (isPost && (path == "/api/confirm" || path == "/api/me/password"));
        if (takesPassword && PlainHttp.Exposed(context))
        {
            return PlainHttp.Refuse();
        }

        if (isSignedIn || isOpen)
        {
            return null;
        }

        return path.StartsWithSegments("/api")
            ? Results.Json(new { error = "Sign-in required." }, statusCode: StatusCodes.Status401Unauthorized)
            : Results.Redirect("/signin.html");
    }

    // only what our own page sends counts, or another site could use up a visitor's share
    private static bool IsFlooding(HttpContext context)
    {
        if (!context.Request.Headers.ContainsKey(Access.Header) || AtServer.Here(context))
        {
            return false;
        }

        var address = ActivityLog.Address(context);
        if (context.RequestServices.GetRequiredService<SignInFlood>().Let(address, out var isJustOut))
        {
            return false;
        }

        if (isJustOut)
        {
            context.RequestServices.GetRequiredService<ActivityLog>().Record(
                ActivityLog.Who(context),
                address,
                "sign-in",
                "signin.flood",
                "Sign-in requests blocked for 15 minutes",
                "failed",
                $"More than {SignInFlood.Stubborn} requests in one minute from this address");
        }

        return true;
    }

    private static bool IsOpen(PathString path) =>
        path == "/signin.html"
        || path.StartsWithSegments("/Assets")
        || path.StartsWithSegments("/favicon.svg")
        || path.StartsWithSegments("/favicon-dev.svg")
        || path == "/api/health"
        || path.StartsWithSegments("/api/signin")
        || path.StartsWithSegments("/api/setup")
        || path == "/api/signout"
        || path.StartsWithSegments("/api/update/watch")
        || path.StartsWithSegments(BootApi.Start)
        || ForClients(path);

    // one that doesn't say how big it is gets cut off by the server at the same size
    private static bool IsTooBig(HttpContext context)
    {
        var most = MostBytes(context.Request.Path);
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } body)
        {
            body.MaxRequestBodySize = most;
        }

        return context.Request.ContentLength > most;
    }

    private static long MostBytes(PathString path)
    {
        if (path == "/api/clients/help")
        {
            return HelpBytes;
        }

        if (path == "/api/clients/done" || path == "/api/clients/inventory" || path == "/api/clients/jobs/done")
        {
            return ClientBytes;
        }

        return path == ImagesApi.PiecePath ? Images.Piece : FormBytes;
    }
}
