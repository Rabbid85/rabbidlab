using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace RabbidLab.Server;

/// <summary>links from an alert to the page in the console that shows it</summary>
public sealed class ConsoleLinks(IServer server, ConsoleNames names)
{
    /// <summary>null for an alert with no page, and in Docker where we only know the container's names</summary>
    public string? To(string? page)
    {
        if (page is null || Product.InContainer)
        {
            return null;
        }

        var listening = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        return Address(listening, Host()) is { } address ? $"{address}/#{page}" : null;
    }

    /// <summary>https before http, and port 443 before the console's own because its address needs no port</summary>
    public static string? Address(IEnumerable<string> listening, string host)
    {
        var console = listening
            .Select(ConsoleAddress.ParseUrl)
            .OfType<Uri>()
            .OrderByDescending(url => url.Scheme == "https")
            .ThenByDescending(url => url.IsDefaultPort)
            .FirstOrDefault();
        if (console is null)
        {
            return null;
        }

        var port = console.IsDefaultPort ? "" : $":{console.Port}";
        return $"{console.Scheme}://{host}{port}";
    }

    // a name added in Settings, then the one from Setup, then the computer's own
    private string Host()
    {
        if (names.All().FirstOrDefault() is { } added)
        {
            return added.Full;
        }

        var name = names.Install.Name() ?? Environment.MachineName.ToLowerInvariant();
        return names.Full(name);
    }
}
