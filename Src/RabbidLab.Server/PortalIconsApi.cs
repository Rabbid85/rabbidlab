namespace RabbidLab.Server;

public static class PortalIconsApi
{
    public static void MapPortalIconsApi(this WebApplication app)
    {
        app.MapGet("/api/links/portals/icons", View);
        app.MapGet("/api/links/portals/icons/{host}", Icon);
    }

    private static IResult View(HttpContext context, PortalIcons icons)
    {
        if (!Access.Can(context, Permissions.LinksView))
        {
            return Access.NotAllowed();
        }
        var (stamps, isPulling) = icons.Now();
        return Results.Ok(new { icons = stamps, pulling = isPulling });
    }

    private static IResult Icon(string host, HttpContext context, PortalIcons icons)
    {
        if (!Access.Can(context, Permissions.LinksView))
        {
            return Access.NotAllowed();
        }
        if (icons.Get(host) is not { } icon)
        {
            return Results.NotFound();
        }

        // an SVG can have scripts in it, and this one came from somebody else's site
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return Results.Bytes(icon.Bytes, icon.Type);
    }
}
