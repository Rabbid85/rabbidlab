using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace RabbidLab.Setup;

public sealed partial class Engine
{
    /// <summary>everything takes the settings, saved credentials and logs along too</summary>
    public void Uninstall(bool everything)
    {
#if PREVIEW
        throw new InvalidOperationException("This is a preview build of Setup. It does not remove Rabbid Lab.");
#else
        MakeDataFolder();
        OpenUninstallLog();
        using (log)
        {
            try
            {
                WriteStart($"Rabbid Lab {Version} removal");
                Remove(everything);
                log.Write("Removal completed.");
            }
            catch (Exception e)
            {
                // closed to delete the data folder it's in, and that didn't work
                if (!log.IsOpen)
                {
                    OpenUninstallLog();
                }

                log.Write("FAILED: " + e);
                throw;
            }
        }
#endif
    }

#if !PREVIEW
    // the log goes in the data folder, the program folder is about to be deleted
    private static void MakeDataFolder()
    {
        if (Directory.Exists(Edition.DataDir))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Edition.DataDir, OnlyAdministrators());
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // no log then
        }
    }

    private void OpenUninstallLog()
    {
        try
        {
            log.Open(Path.Combine(Edition.DataDir, "uninstall.log"));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // everything still gets removed, and the last page says how it went
        }
    }

    // the same rights the console gives its data folder
    private static DirectorySecurity OnlyAdministrators()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var account in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
        {
            var everythingInside = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(account, null),
                FileSystemRights.FullControl,
                everythingInside,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return security;
    }

    private void Remove(bool everything)
    {
        var folder = InstalledFolder();
        if (everything)
        {
            var aliases = new DnsAliases(log);
            aliases.RemoveAll();
            DnsMessage = aliases.Message;
            RemoveClientHere();
        }

        var service = new ConsoleService(log);
        log.Step("Stopping the Rabbid Lab service", 0.05);
        service.Stop();
        ProgramFiles.EndRunningCopies(folder, log);

        log.Step("Removing the Rabbid Lab service", 0.15);
        service.Delete();
        RemoveExclusions(folder);

        log.Step("Removing the Windows Firewall rule", 0.25);
        Firewall.RemoveAll(log);

        log.Step("Removing the certificate created by Setup", 0.35);
        CertificateStores.RemoveOwn();

        log.Step("Removing shortcuts", 0.45);
        Shortcuts.Remove();

        log.Step("Removing program files", 0.55);
        if (Directory.Exists(folder))
        {
            MoveSelfOutOf(folder);
            using var payload = Payload.Program();
            LeftoverMessage = ProgramFolder.Remove(folder, payload, log.Write);
        }

        log.Step("Removing registry entries", 0.75);
        Registration.Remove();

        if (everything)
        {
            RemoveData();
        }

        log.Step("Completed", 1);
    }

    private static string InstalledFolder()
    {
        using var saved = Registry.LocalMachine.OpenSubKey(Registration.SavedKey);
        return saved?.GetValue("InstallDir") as string ?? Edition.ProgramDir;
    }

    // with this server gone, nothing could ever unlock its client
    private void RemoveClientHere()
    {
        var client = ClientHere.Find();
        if (client != null)
        {
            log.Step("Uninstalling the Rabbid Lab client from this computer", 0.03);
            ClientMessage = ClientHere.Uninstall(client, log.Write)
                ?? "The Rabbid Lab client on this computer was connected to this server, so it was uninstalled too.";
        }
    }

    private void RemoveExclusions(string folder)
    {
        try
        {
            Defender.RemoveExclusions(folder);
            log.Write("Removed the Microsoft Defender exclusions for Rabbid Lab, if there were any.");
        }
        catch (Exception e)
        {
            log.Write("Could not remove the Microsoft Defender exclusion: " + e.Message);
        }
    }

    // windows won't delete a running exe, but it does move one
    private static void MoveSelfOutOf(string folder)
    {
        var self = Assembly.GetExecutingAssembly().Location;
        var root = Path.GetFullPath(folder).TrimEnd('\\');
        if (!self.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) || !File.Exists(self))
        {
            return;
        }

        // only within one drive though, so a program on another drive goes next to its folder
        var temp = Path.GetTempPath();
        var isSameDrive = string.Equals(Path.GetPathRoot(temp), Path.GetPathRoot(root), StringComparison.OrdinalIgnoreCase);
        var target = isSameDrive ? temp : Path.GetDirectoryName(root) ?? temp;
        MovedSelf = Path.Combine(target, $"RabbidLab-Remove-{Guid.NewGuid():N}.exe");
        File.Move(self, MovedSelf);
    }

    private void RemoveData()
    {
        log.Step("Deleting settings, saved credentials and encryption keys", 0.82);

        // the log is in there too
        log.Dispose();
        if (Directory.Exists(Edition.DataDir))
        {
            BusyFile.Retry(() => Directory.Delete(Edition.DataDir, recursive: true));
        }

        log.Step("Removing event log sources and temporary files", 0.92);
        Registration.RemoveEventSources();
        RemoveTemporaryFiles(Path.GetTempPath());
        RemoveTemporaryFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));
    }

    // Setup's logs, its moved copies and the newer versions it downloaded
    private static void RemoveTemporaryFiles(string temp)
    {
        try
        {
            var self = Assembly.GetExecutingAssembly().Location;
            foreach (var file in Directory.GetFiles(temp, "RabbidLab-*").Where(file => !IsSamePath(file, self)))
            {
                TryDelete(() => File.Delete(file));
            }

            foreach (var download in Directory.GetDirectories(temp, "RabbidLab-Setup-*").Where(SetupUpdate.IsDownloadFolder))
            {
                if (!IsSamePath(download, Path.GetDirectoryName(self)))
                {
                    TryDelete(() => Directory.Delete(download, recursive: true));
                }
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // no such folder, or it can't be read
        }
    }

    private static bool IsSamePath(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            // still open somewhere, windows clears that folder itself
        }
    }
#endif
}
