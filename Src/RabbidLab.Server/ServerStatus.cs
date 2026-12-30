using System.Runtime.InteropServices;
using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed record StatusReport(
    string Product,
    string Version,
    bool Dev,
    string Server,
    string Platform,
    string Os,
    string DotNet,
    DateTime StartedAt,
    string Repository,
    string DataFolder);

public sealed class ServerStatus(DataFolder folder)
{
    private readonly DateTime started = DateTime.UtcNow;

    // .NET would say Microsoft Windows 10.0.26300, people say Windows 11 Pro 25H2
    private readonly string os = OperatingSystem.IsWindows() ? WindowsVersion.Name() : RuntimeInformation.OSDescription;

    public StatusReport Read() => new(
        Product.Name,
        Product.Version,
        Product.Dev,
        Environment.MachineName,
        Product.Platform,
        os,
        RuntimeInformation.FrameworkDescription,
        started,
        Product.Repository,
        folder.Path);
}

public static class StatusApi
{
    public static void MapStatusApi(this WebApplication app) =>
        app.MapGet("/api/status", (ServerStatus status) => status.Read());
}
