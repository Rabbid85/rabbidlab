using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>the host name Setup was given for the console, and the DNS alias it added for it</summary>
public interface IInstallName
{
    string? Name();

    DnsAlias? Alias();

    /// <summary>the console stops using the host name</summary>
    void Forget();

    /// <summary>it's out of DNS, so the uninstaller doesn't have to try</summary>
    void ForgetAlias();
}

public sealed class RegistryInstallName : IInstallName
{
    public string? Name() => SetupRegistry.Read("ExtraName") is string { Length: > 0 } name ? name.ToLowerInvariant() : null;

    public DnsAlias? Alias()
    {
        var saved = SetupRegistry.Read("DnsAlias") as string;
        return saved?.Split('|') is [var name, var zone, var server, var target] ? new DnsAlias(name, zone, server, target) : null;
    }

    public void Forget()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.LocalMachine.OpenSubKey(SetupRegistry.KeyPath, writable: true);
            key?.SetValue("ExtraName", "");
        }
    }

    public void ForgetAlias()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Registry.LocalMachine.OpenSubKey(SetupRegistry.KeyPath, writable: true);
            key?.DeleteValue("DnsAlias", throwOnMissingValue: false);
        }
    }
}
