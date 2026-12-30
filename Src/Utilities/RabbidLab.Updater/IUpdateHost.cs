namespace RabbidLab.Updater;

/// <summary>an installation nobody chose; Problem is null once the installer runs</summary>
public sealed record UpdateAttempt(string Version, string? Problem);

/// <summary>what the console knows and the engine doesn't</summary>
public interface IUpdateHost
{
    /// <summary>Rabbid Lab or Rabbid Lab Dev, the release signature covers it</summary>
    string ProductName { get; }

    /// <summary>the version that runs now</summary>
    string Version { get; }

    /// <summary>the data folder, the engine keeps an Updates folder and version.txt in it</summary>
    string Folder { get; }

    /// <summary>true as a Windows service, false in Docker</summary>
    bool CanInstall { get; }

    /// <summary>installs by itself while nobody uses the console, otherwise only when it's chosen</summary>
    bool Automatic { get; }

    /// <summary>only for the ones the engine started, Install now has a callback of its own</summary>
    void Record(UpdateAttempt attempt);
}
