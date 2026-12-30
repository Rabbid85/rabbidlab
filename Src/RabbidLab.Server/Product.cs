using System.Reflection;

namespace RabbidLab.Server;

/// <summary>which edition this is. Dev installs next to the release with its own name, port, data folder and service</summary>
public static class Product
{
#if DEV
    public static readonly bool Dev = true;
    public const string Name = "Rabbid Lab Dev";
    public const int DefaultPort = 8421;
#else
    public static readonly bool Dev = false;
    public const string Name = "Rabbid Lab";
    public const int DefaultPort = 8420;
#endif

    /// <summary>the same in both editions, for versions, releases and signing</summary>
    public const string Software = "Rabbid Lab";

    /// <summary>releases and updates come from here</summary>
    public const string Repository = "https://github.com/Rabbid85/rabbidlab";

    private static readonly Assembly Server = typeof(Product).Assembly;

    /// <summary>the app's name in messages. Name is for the service, the data folder and keys</summary>
    public static string Title => Software;

    /// <summary>the lab's own name when it has one, who alerts and mail come from</summary>
    public static string Lab => Brand.Named ?? Software;

    // the build puts its commit behind a +
    public static string Version { get; } =
        (Server.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>the client this server hands out, it only changes when the client does</summary>
    public static string ClientVersion { get; } = Metadata("ClientVersion")!;

    /// <summary>built on a PC, the release with the same version counts as newer</summary>
    public static bool Test { get; } = Metadata("TestBuild") == "true";

    public static bool InContainer { get; } = Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true";

    public static string Platform
    {
        get
        {
            if (InContainer)
            {
                return "Docker";
            }

            if (OperatingSystem.IsWindows())
            {
                return "Windows";
            }

            return OperatingSystem.IsLinux() ? "Linux" : "macOS";
        }
    }

    private static string? Metadata(string key) =>
        Server.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;
}
