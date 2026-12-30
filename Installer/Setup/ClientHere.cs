using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Setup;

/// <summary>the client on this same computer; it goes along with its server, or it stays locked to one that's gone</summary>
internal static class ClientHere
{
    // all of these are the client's own names
    private const string UpgradeCode = "{C344F3AC-01E7-4D01-AB7E-C0BB0DF38689}";
    private const string ServiceName = "RabbidLabClient";
    private const string VendorKey = @"SOFTWARE\Rabbid Lab";
    private const string SettingsKey = @"SOFTWARE\Rabbid Lab\Client";
    private const string PolicyKey = @"SOFTWARE\Policies\Rabbid Lab\Client";

    private static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Rabbid Lab Client");

    /// <summary>its product code when it belongs to the server on this computer, otherwise null</summary>
    public static string Find()
    {
        try
        {
            var product = ProductCode();
            return product != null && ClientPlan.Ours(Server(), ServerPorts(), IsThisComputer) ? product : null;
        }
        catch (Exception e) when (IsNoAccess(e))
        {
            return null;
        }
    }

    /// <summary>how many other computers have this server's client, and after how many days they unlock</summary>
    public static (int Others, int Days) Others()
    {
        try
        {
            var file = Path.Combine(Edition.DataDir, "clients.json");
            return ClientPlan.Others(File.Exists(file) ? File.ReadAllBytes(file) : null, Environment.MachineName);
        }
        catch (Exception e) when (IsNoAccess(e))
        {
            return (0, ClientPlan.UsualDays);
        }
    }

    /// <summary>null when it's uninstalled, otherwise what went wrong</summary>
    public static string Uninstall(string product, Action<string> log)
    {
        try
        {
            StopService(log);
            Unlock();
            var problem = RunInstaller(product, log);
            if (problem != null)
            {
                return $"Setup could not uninstall the Rabbid Lab client from this computer ({problem}). Its uninstall lock was removed. Uninstall the client from Settings > Apps > Installed apps.";
            }

            DeleteLeftovers(log);
            return null;
        }
        catch (Exception e) when (IsNoAccess(e) || e is Win32Exception || e is InvalidOperationException)
        {
            log("Could not uninstall the Rabbid Lab client: " + e);
            return $"Setup could not uninstall the Rabbid Lab client from this computer ({e.Message.Trim().TrimEnd('.')}).";
        }
    }

    private static bool IsNoAccess(Exception e) => e is IOException || e is UnauthorizedAccessException || e is SecurityException;

    // the name in Installed apps can be anything, the upgrade code is always the same
    private static string ProductCode()
    {
        var code = new StringBuilder(39);
        return MsiEnumRelatedProducts(UpgradeCode, 0, 0, code) == 0 ? code.ToString() : null;
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, StringBuilder productCode);

    // Group Policy wins, same as in the client
    private static string Server()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        foreach (var path in new[] { PolicyKey, SettingsKey })
        {
            using var key = machine.OpenSubKey(path);
            var server = (key?.GetValue("Server") as string)?.Trim();
            if (!string.IsNullOrEmpty(server))
            {
                return server;
            }
        }

        return null;
    }

    private static List<int> ServerPorts()
    {
        using var saved = Registry.LocalMachine.OpenSubKey(Registration.SavedKey);
        var ports = new List<int> { saved?.GetValue("Port") as int? ?? Edition.DefaultPort };
        if (saved?.GetValue("Also443") as int? == 1)
        {
            ports.Add(443);
        }

        return ports;
    }

    private static bool IsThisComputer(string host)
    {
        if (new[] { "localhost", Environment.MachineName }.Contains(host, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            var own = NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
                .Select(unicast => unicast.Address)
                .Concat(new[] { IPAddress.Loopback, IPAddress.IPv6Loopback });
            return Dns.GetHostAddresses(host).Intersect(own).Any();
        }
        catch (Exception e) when (e is SocketException || e is NetworkInformationException || e is ArgumentException)
        {
            return false;
        }
    }

    private static void StopService(Action<string> log)
    {
        try
        {
            using var service = new ServiceController(ServiceName);
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                log("Stopped the client's service.");
            }
        }
        catch (Exception e) when (e is InvalidOperationException || e is System.ServiceProcess.TimeoutException || e is Win32Exception)
        {
            // fine, windows installer stops it too
            log("The client's service was not stopped: " + e.Message);
        }
    }

    // nothing left that locks it, and the installer is told it may go
    private static void Unlock()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var settings = machine.CreateSubKey(SettingsKey);
        foreach (var name in new[] { "LastContact", "UninstallCode", "UnlockAfterDays", "CodeUnlockedUntil", "CodeUsed", "RemovalUntil" })
        {
            settings.DeleteValue(name, throwOnMissingValue: false);
        }

        settings.SetValue("RemovalAllowed", "yes", RegistryValueKind.String);

        var identity = Path.Combine(DataDir, "identity.dat");
        if (File.Exists(identity))
        {
            File.Delete(identity);
        }
    }

    private static string RunInstaller(string product, Action<string> log)
    {
        const int alreadyGone = 1605;
        const int needsRestart = 3010;

        var arguments = $"/x {product} /qn /norestart";
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var installer = Process.Start(info);
        if (!installer.WaitForExit(5 * 60 * 1000))
        {
            log("Windows Installer was still uninstalling the client after five minutes. Setup did not wait longer.");
            return "Windows Installer did not finish in five minutes";
        }

        var code = installer.ExitCode;
        log($"> msiexec.exe {arguments} ({code})");
        return code == 0 || code == needsRestart || code == alreadyGone ? null : $"Windows Installer returned {code}";
    }

    // the client's installer keeps these for a reinstall, but they point at a server that's gone
    private static void DeleteLeftovers(Action<string> log)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            machine.DeleteSubKeyTree(SettingsKey, throwOnMissingSubKey: false);
            if (IsEmpty(VendorKey))
            {
                machine.DeleteSubKey(VendorKey, throwOnMissingSubKey: false);
            }

            if (Directory.Exists(DataDir))
            {
                Directory.Delete(DataDir, recursive: true);
            }

            log("Uninstalled the Rabbid Lab client from this computer.");
        }
        catch (Exception e) when (IsNoAccess(e))
        {
            log("Uninstalled the Rabbid Lab client. Some of its leftovers could not be deleted: " + e.Message);
        }
    }

    private static bool IsEmpty(string path)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(path);
        return key != null && key.SubKeyCount == 0 && key.ValueCount == 0;
    }
}
