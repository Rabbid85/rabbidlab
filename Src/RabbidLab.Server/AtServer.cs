using System.Net;

namespace RabbidLab.Server;

/// <summary>
/// Whether a request is from a browser on the server itself, which is never locked out and sets up without the setup code.
/// A proxy or tunnel on this computer connects from the same address, so the address alone isn't enough.
/// </summary>
public static class AtServer
{
    // What a proxy or a tunnel adds to a request it passes on (X-Original-*: forwarded headers this server already took).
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
        // Asked for by a localhost name: a proxy that keeps the address people typed, or another site's page, has another.
        var host = request.Host.Host.Trim('[', ']');
        var named = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(Addresses.Normal(ip)));
        // On the port it arrived at: a forwarder listens on another. Unknown (0) when there is no socket, as in the tests.
        var port = context.Connection.LocalPort;
        return named && (port <= 0 || (request.Host.Port ?? (request.IsHttps ? 443 : 80)) == port);
    }

    /// <summary>Whether Rabbid Lab may be set up from here without the setup code: the server itself, or no network at all.</summary>
    public static bool Setup(HttpContext context) => context.Connection.RemoteIpAddress is null || Here(context);
}
