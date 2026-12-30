using System;
using System.IO;

namespace RabbidLab.Setup;

/// <summary>installs and removes without a window; answers with the exit code and writes the rest to a log</summary>
public sealed class QuietSetup(string log)
{
    private const int Failed = 1;
    private const int NotAccepted = 2;

    public int Install(Choices choices, string[] args)
    {
        // there's no page to accept it on
        if (!choices.AcceptLicense && !CommandLine.Has(args, "acceptlicense"))
        {
            Write("Installation did not start. A quiet installation requires acceptance of the license agreement and the Use at your own risk notice. Specify /acceptlicense, or set AcceptLicense=\"yes\" in the answer file. The license agreement is in LICENSE.txt, and the notice is in RISK-NOTICE.txt.");
            return NotAccepted;
        }

        // no desktop shortcut unless it was asked for, an update keeps what's there
        if (choices.InstalledVersion == null && choices.ConfigFile == null && !CommandLine.Has(args, "desktop"))
        {
            choices.Desktop = false;
        }

        if (!CommandLine.Has(args, SetupUpdate.NoCheck) && InstallNewer(choices, args) is int code)
        {
            return code;
        }

        var engine = new Engine(null);
        var answers = choices.ConfigFile != null ? $", using the answer file {choices.ConfigFile}" : "";
        var result = Run($"Installing Rabbid Lab {Engine.Version} in quiet mode on port {choices.Port}{answers}", () => engine.Install(choices));
        if (result == 0)
        {
            WriteIfAny(engine.DnsMessage);
        }
        else if (engine.ServiceLeftStopped)
        {
            Write($"The {Edition.Name} service is stopped, and Setup could not start it again.");
        }

        return result;
    }

    public int Remove(bool everything)
    {
        var engine = new Engine(null);
        var what = everything ? "Removing Rabbid Lab and all associated data" : "Removing Rabbid Lab and retaining its settings";
        var result = Run(what, () => engine.Uninstall(everything));

        // what's left to remove by hand
        WriteIfAny(engine.ClientMessage);
        WriteIfAny(engine.LeftoverMessage);
        WriteIfAny(engine.DnsMessage);
        return result;
    }

    public void Write(string line)
    {
        try
        {
            File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}\r\n");
        }
        catch (Exception)
        {
            // the exit code still says what happened
        }
    }

    // the newer Setup's exit code, or null when there's none or it can't be downloaded
    private int? InstallNewer(Choices choices, string[] args)
    {
        var newer = SetupUpdate.Latest();
        if (newer == null || !newer.IsNewer)
        {
            return null;
        }

        try
        {
            var setup = newer.Download();
            Write($"Version {newer.Version} is available. Setup downloaded and verified it, and is installing it in place of version {Engine.Version}.");
            using var installer = SetupUpdate.Run(setup, args, choices);
            installer.WaitForExit();
            return installer.ExitCode;
        }
        catch (Exception e) when (SetupUpdate.IsDownloadProblem(e))
        {
            Write($"Version {newer.Version} is available but could not be downloaded ({e.Message.TrimEnd('.')}). Installing version {Engine.Version} instead. Rabbid Lab updates itself to the latest version shortly after it starts.");
            return null;
        }
    }

    private int Run(string what, Action work)
    {
        Write(what + "...");
        try
        {
            work();
            Write("Completed successfully.");
            return 0;
        }
        catch (Exception e)
        {
            Write("FAILED: " + e);
            return Failed;
        }
    }

    private void WriteIfAny(string message)
    {
        if (message != null)
        {
            Write(message);
        }
    }
}
