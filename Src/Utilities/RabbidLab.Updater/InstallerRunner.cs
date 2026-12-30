using System.Diagnostics;

namespace RabbidLab.Updater;

public interface IInstallerRunner
{
    void Run(string installer, string log);
}

/// <summary>starts Setup without a window, it keeps the settings and restarts the service</summary>
public sealed class InstallerRunner : IInstallerRunner
{
    public void Run(string installer, string log)
    {
        var start = new ProcessStartInfo(installer)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("/quiet");
        start.ArgumentList.Add("/acceptlicense");

        // this one is verified, Setup shouldn't look for another
        start.ArgumentList.Add("/noupdatecheck");
        start.ArgumentList.Add("/log=" + log);
        using var started = Process.Start(start);
    }
}

/// <summary>Windows won't run the installer; the message says what blocked it and how to allow it</summary>
public sealed class InstallerBlockedException(string message, Exception inner) : Exception(message, inner);
