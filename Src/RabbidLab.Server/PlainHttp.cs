using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace RabbidLab.Server;

/// <summary>no password or session goes over plain http from another computer, unless AllowPlainHttp says so</summary>
public static class PlainHttp
{
    private const string Refused =
        "This console uses plain HTTP, so your password and session would be sent unencrypted. Open the console with its https:// address.";

    /// <summary>X-Forwarded-For and -Proto only count from this computer and from Proxy:Trusted</summary>
    public static void AddProxies(this IServiceCollection services) =>
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, config) =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            foreach (var trusted in Split(config["Proxy:Trusted"]))
            {
                if (IPAddress.TryParse(trusted, out var address))
                {
                    options.KnownProxies.Add(address);
                }
                else if (System.Net.IPNetwork.TryParse(trusted, out var network))
                {
                    options.KnownIPNetworks.Add(network);
                }
            }
        });

    public static bool Exposed(HttpContext context) =>
        IsPlain(context) && !context.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("AllowPlainHttp");

    /// <summary>refused or allowed for the sign-in page, null when there's nothing to say</summary>
    public static string? Said(HttpContext context)
    {
        if (!IsPlain(context))
        {
            return null;
        }

        return Exposed(context) ? "refused" : "allowed";
    }

    public static IResult Refuse() => Results.Json(new { error = Refused, plain = true }, statusCode: StatusCodes.Status403Forbidden);

    private static string[] Split(string? list) =>
        (list ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // no address means it never left this process
    private static bool IsPlain(HttpContext context) =>
        !context.Request.IsHttps
        && context.Connection.RemoteIpAddress is { } from
        && !IPAddress.IsLoopback(Addresses.Normal(from));
}
