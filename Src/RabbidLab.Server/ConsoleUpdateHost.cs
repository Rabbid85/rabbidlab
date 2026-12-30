using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>what the update engine wants to know about the console</summary>
public sealed class ConsoleUpdateHost(SettingsStore settings, DataFolder folder, ActivityLog log) : IUpdateHost
{
    /// <summary>who the activity log names when an update installed by itself</summary>
    public static string AutomaticBy => Product.Title + " (automatic installation)";

    /// <summary>in Docker the image is replaced instead</summary>
    public static bool SelfInstalls => OperatingSystem.IsWindows() && !Product.InContainer;

    /// <summary>a test build is older than the release with its number, so it still gets that one</summary>
    public string Version => Product.Test ? $"{Product.Version}-test" : Product.Version;

    /// <summary>Dev only takes releases signed as Dev, and the release only its own</summary>
    public string ProductName => Product.Name;

    public string Folder => folder.Path;

    public bool CanInstall => SelfInstalls;

    public bool Automatic => settings.Current.AutomaticUpdates;

    public void Record(UpdateAttempt attempt)
    {
        var what = $"Install update: {Product.Software} {attempt.Version}";
        log.Record(
            AutomaticBy,
            null,
            "admin",
            "update.install",
            what,
            attempt.Problem is null ? "ok" : "failed",
            attempt.Problem,
            target: ActivityEntry.ThisServer);
    }
}

public sealed class UpdateWorker(UpdateEngine engine) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stop) => engine.Run(stop);
}
