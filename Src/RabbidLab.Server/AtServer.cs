using System.Net;

namespace RabbidLab.Server;

/// <summary>True if the request comes from a browser on the server itself (never locked out, no setup code needed). A local proxy or tunnel has the same address, so the address alone isn't enough.</summary>
public static class AtServer
{
    // Headers a proxy or tunnel adds (X-Original-* = forwarded headers this server already consumed).
    private static readonly string[] Passed =
    [
        "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Forwarded-Server", "X-Original-For", "X-Original-Host", "X-Original-Proto",
        "Forwarded", "Via", "X-Real-IP", "True-Client-IP", "CF-Connecting-IP", "CF-Ray", "X-ARR-LOG-ID",
    ];

    /// <summary>From a browser on the server itself, opened at its localhost address.</summary>
    public static bool Here(HttpContext context)
    {
        var request = context.Request;
        if (context.Connection.RemoteIpAddress is not { } from || !IPAddress.IsLoopback(Addresses.Normal(from)))
        {
            return false;
        }
        // Proxy:SameComputer: a proxy on this computer sends people here, so nobody counts as the server itself.
        if (context.RequestServices.GetService<IConfiguration>()?.GetValue<bool>("Proxy:SameComputer") == true)
        {
            return false;
        }
        // Passed on by a proxy: it says so, or speaks HTTP/1.0 as nginx does unless told otherwise.
        if (Passed.Any(request.Headers.ContainsKey) || request.Protocol == "HTTP/1.0")
        {
            return false;
        }
        // Must be asked for by a localhost name. A proxy that keeps the typed address, or another site's page, has a different host.
        var host = request.Host.Host.Trim('[', ']');
        var named = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(Addresses.Normal(ip)));
        // Must arrive on the console's own port: a forwarder listens on another. 0 when there is no socket (tests).
        var port = context.Connection.LocalPort;
        return named && (port <= 0 || (request.Host.Port ?? (request.IsHttps ? 443 : 80)) == port);
    }

    /// <summary>Whether Rabbid Lab may be set up from here without the setup code: the server itself, or no network at all.</summary>
    public static bool Setup(HttpContext context) => context.Connection.RemoteIpAddress is null || Here(context);
}
