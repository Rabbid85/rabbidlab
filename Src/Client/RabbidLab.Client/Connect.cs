using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>a server to connect to, from the Connect window or --join</summary>
internal sealed class JoinLink
{
    /// <summary>it never says which server, whoever sits at the computer could read it</summary>
    public const string LockedNote = "This computer is locked to its current server. To connect it to a different server, unlock it first: click Uninstall in the Rabbid Lab Client window and enter the uninstall code.";

    public const string HttpsOnly = "The client connects only over https://. Enter the server's https:// address.";

    /// <summary>a typed address has no fingerprint with it, so Windows has to trust the certificate</summary>
    public const string Typed = "Enter the server's https:// address. If Windows doesn't trust the server's certificate, install the client from the server's console instead: that download already knows its server.";

    public string Server { get; set; } = "";
    public string Fingerprint { get; set; } = "";

    /// <summary>null when it's good to save</summary>
    public string? Problem()
    {
        // it goes on a command line
        if (Server.Any(letter => char.IsWhiteSpace(letter) || letter is '"' or '\\'))
        {
            return "The server address can't contain spaces, quotes or backslashes.";
        }

        if (Server.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return HttpsOnly;
        }

        if (!Uri.TryCreate(Server, UriKind.Absolute, out var address) || address.Scheme != "https" || address.Host.Length == 0)
        {
            return "Enter the full server address, starting with https://. Example: https://rabbidlab.example.com:8420";
        }

        if (Fingerprint.Length > 0 && !Regex.IsMatch(Fingerprint, "^[0-9A-F]{64}$"))
        {
            return "The fingerprint must be 64 characters (0-9 and A-F).";
        }

        return null;
    }

    /// <summary>if this computer is locked to another server. Pointing it here would get around the uninstall lock</summary>
    public bool IsLocked()
    {
        var settings = Settings.Read();
        var current = settings.Server ?? settings.Plain;
        return current is not null && !string.Equals(current, Server, StringComparison.OrdinalIgnoreCase) && !Removal.Allowed;
    }

    /// <summary>saves it, and asks for administrator rights when it has to. Returns the exit code</summary>
    public int Run()
    {
        if (Problem() is { } problem)
        {
            return Refuse(problem, 2);
        }

        if (IsLocked())
        {
            return Refuse(LockedNote, 2);
        }

        if (!Elevation.IsAdministrator())
        {
            return RunAsAdministrator();
        }

        try
        {
            Save();
            RestartService();
            return 0;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return Refuse($"Could not save the server address: {e.Message}", 1);
        }
    }

    private int RunAsAdministrator()
    {
        try
        {
            using var elevated = StartAsAdministrator();
            elevated.WaitForExit();
            return elevated.ExitCode;
        }
        catch (Win32Exception)
        {
            return Refuse("Connecting this computer to a server requires administrator rights. Run the command again and select Yes when Windows asks.", 5);
        }
    }

    /// <summary>runs --join with administrator rights. Throws Win32Exception when they said no</summary>
    public Process StartAsAdministrator() => Elevation.Start($"--join \"{Server}\" \"{Fingerprint}\"");

    // a Windows program has no console of its own, so there's a message box too
    private static int Refuse(string why, int exitCode)
    {
        Console.Error.WriteLine(why);
        if (Environment.UserInteractive)
        {
            MessageBox.Show(why, "Rabbid Lab Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        return exitCode;
    }

    private void Save()
    {
        using var installed = MachineKey.Create(Settings.InstalledKey);
        installed.SetValue("Server", Server);
        installed.SetValue("CertificateFingerprint", Fingerprint);
    }

    // so it joins now and not at its next check-in
    private static void RestartService()
    {
        try
        {
            using var service = new ServiceController(ClientService.Name);
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
            }

            service.Start();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            // it's saved, the next check-in reads it
        }
    }
}
