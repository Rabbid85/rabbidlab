using System.Net;

namespace RabbidLab.Server;

/// <summary>a browser on the server itself, that one is never locked out and needs no setup code</summary>
public static class AtServer
{
    // a proxy or a tunnel on this computer comes from the same address as we do, but it adds one of these
    private static readonly string[] ProxyHeaders =
    [
        "X-Forwarded-For",
        "X-Forwarded-Host",
        "X-Forwarded-Proto",
        "X-Forwarded-Server",
        "X-Original-For",
        "X-Original-Host",
        "X-Original-Proto",
        "Forwarded",
        "Via",
        "X-Real-IP",
        "True-Client-IP",
        "CF-Connecting-IP",
        "CF-Ray",
        "X-ARR-LOG-ID",
    ];

    /// <summary>opened at its localhost address, with no proxy in between</summary>
    public static bool Here(HttpContext context)
    {
        if (context.Connection.RemoteIpAddress is not { } from || !IPAddress.IsLoopback(Addresses.Normal(from)))
        {
            return false;
        }

        return !IsProxied(context) && IsLoopback(context.Request.Host.Host) && IsOnOwnPort(context);
    }

    /// <summary>may set us up without the setup code: the server itself, or no network at all</summary>
    public static bool Setup(HttpContext context) => context.Connection.RemoteIpAddress is null || Here(context);

    public static bool IsLocalhost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    private static bool IsProxied(HttpContext context)
    {
        // Proxy:SameComputer is for a proxy here that doesn't say it's one
        if (context.RequestServices.GetService<IConfiguration>()?.GetValue<bool>("Proxy:SameComputer") == true)
        {
            return true;
        }

        // nginx speaks HTTP/1.0 until somebody tells it not to, no browser does
        return ProxyHeaders.Any(context.Request.Headers.ContainsKey) || context.Request.Protocol == "HTTP/1.0";
    }

    // a proxy that keeps what was typed, or another site's page, comes with some other name
    private static bool IsLoopback(string host)
    {
        var name = host.Trim('[', ']');
        return IsLocalhost(name) || (IPAddress.TryParse(name, out var address) && IPAddress.IsLoopback(Addresses.Normal(address)));
    }

    // a forwarder listens on some other port. It's 0 in the tests, there's no socket
    private static bool IsOnOwnPort(HttpContext context)
    {
        var port = context.Connection.LocalPort;
        var asked = context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80);
        return port <= 0 || asked == port;
    }
}
