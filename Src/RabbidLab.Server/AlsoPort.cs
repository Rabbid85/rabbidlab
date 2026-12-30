using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>what turning port 443 on or off does to this computer</summary>
public interface IAlsoPort
{
    /// <summary>save it, and the firewall rule when Setup made one for the console</summary>
    void Want(bool on);

    /// <summary>two seconds from now so the page gets its answer first, false when we aren't a service</summary>
    bool Restart();
}

public sealed class InstalledAlsoPort(ILogger<InstalledAlsoPort> log) : IAlsoPort
{
    private const string SavedName = "Also443";

    private static string Rule => $"{Product.Name} (port {ConsoleAlso.Port})";

    /// <summary>needed before there are any services</summary>
    public static bool IsWanted() => SetupRegistry.IsOn(SavedName);

    public void Want(bool on)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using (var key = Registry.LocalMachine.CreateSubKey(SetupRegistry.KeyPath))
        {
            key.SetValue(SavedName, on ? 1 : 0, RegistryValueKind.DWord);
        }

        // whoever told Setup to leave the firewall alone meant it
        if (!SetupRegistry.IsOn("Firewall"))
        {
            return;
        }

        RunNetsh($"advfirewall firewall delete rule name=\"{Rule}\"");
        if (on && Environment.ProcessPath is { } program)
        {
            RunNetsh($"advfirewall firewall add rule name=\"{Rule}\" dir=in action=allow protocol=TCP localport={ConsoleAlso.Port} "
                + $"program=\"{program}\" profile=domain,private enable=yes "
                + "description=\"Allows other computers to open the Rabbid Lab console on port 443.\"");
        }
    }

    public bool Restart()
    {
        if (!OperatingSystem.IsWindows() || !WindowsServiceHelpers.IsWindowsService())
        {
            return false;
        }

        // a process of its own, it has to outlive the service it stops
        var service = Product.Name.Replace("'", "''");
        var command = $"-NoProfile -NonInteractive -Command \"Start-Sleep -Seconds 2; Restart-Service -Name '{service}' -Force\"";
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe", command) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            log.LogWarning(
                e,
                "The service could not be restarted for port {Port}. Restart {Product} by hand",
                ConsoleAlso.Port,
                Product.Name);
            return false;
        }
    }

    private void RunNetsh(string arguments)
    {
        try
        {
            using var netsh = Process.Start(new ProcessStartInfo("netsh.exe", arguments) { UseShellExecute = false, CreateNoWindow = true });
            netsh?.WaitForExit(15000);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            log.LogWarning(e, "Windows Firewall could not be changed for port {Port}", ConsoleAlso.Port);
        }
    }
}
