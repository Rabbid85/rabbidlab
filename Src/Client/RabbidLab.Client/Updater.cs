using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>keeps the client on the server's version. Each version is installed once a day at most, so a bad MSI doesn't loop</summary>
internal static class Updater
{
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);
    private static DateTime nextTry = DateTime.MinValue;

    // the version the server already knows didn't install
    private static string? toldVersion;

    // the version that was last installed, and when
    private static string TriedFile => Folder.File("last-update.txt");

    // Update the client leaves this to install without a way back
    private static string AnywayFile => Folder.Kept("update-anyway.txt");

    private static string LogFile => Folder.Kept("update.log");

    public static async Task Follow(Status status, CancellationToken stop)
    {
        if (status.ServerVersion is not { } version || !IsNewer(version) || Rollback.Failed == version)
        {
            return;
        }

        if (SinceTried(version) is { } since && since < TimeSpan.FromDays(1))
        {
            NoteFailed(version, since);
            return;
        }

        var settings = Settings.Read();
        if (settings.Server is null || DateTime.UtcNow < nextTry)
        {
            return;
        }

        nextTry = DateTime.UtcNow + Retry;
        DeleteOld();
        var msi = Path.Combine(Folder.Updates, $"RabbidLab-Client-{version}.msi");
        if (!await Download(settings, msi, stop).ConfigureAwait(false))
        {
            Problems.Note("update", $"Could not download client {version} from the server.");
            return;
        }

        if (Rollback.Prepare(version) is { } why && !File.Exists(AnywayFile))
        {
            Problems.Note("update", $"Client {version} was not installed, because the current client could not be kept for a rollback: {why}. The update is tried again in 10 minutes. To install it without a rollback, use Update the client under Actions.");
            return;
        }

        File.Delete(AnywayFile);
        CloseTray();
        Install(msi);
        File.WriteAllText(TriedFile, version);
    }

    private static bool IsNewer(string version) =>
        Version.TryParse(version, out var server) && Version.TryParse(Agent.Version, out var mine) && server > mine;

    // null when this version wasn't tried yet
    private static TimeSpan? SinceTried(string version)
    {
        if (!File.Exists(TriedFile) || File.ReadAllText(TriedFile).Trim() != version)
        {
            return null;
        }

        return DateTime.UtcNow - File.GetLastWriteTimeUtc(TriedFile);
    }

    // it was started a while ago, and this is still the old client
    private static void NoteFailed(string version, TimeSpan since)
    {
        if (toldVersion == version || since <= TimeSpan.FromMinutes(10))
        {
            return;
        }

        toldVersion = version;
        Problems.Note("update", $"Client {version} failed to install{InstallerError()}. The install is retried in 24 hours. See update.log in the client's Service folder on the computer for details.");
    }

    // such as ": Windows Installer error 1603", blank when the log doesn't say
    private static string InstallerError()
    {
        try
        {
            var log = File.ReadAllText(LogFile);
            var ends = Regex.Matches(log, @"Installation success or error status: (\d+)");
            var code = ends.Count > 0 ? ends[ends.Count - 1].Groups[1].Value : "0";
            return code == "0" ? "" : $": Windows Installer error {code}";
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return "";
        }
    }

    private static async Task<bool> Download(Settings settings, string msi, CancellationToken stop)
    {
        try
        {
            using var api = new ServerApi(settings.Server!, settings.Fingerprint);
            return await api.Download("api/clients/download", msi, stop).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            return false;
        }
    }

    // the installer would wait for the program file
    private static void CloseTray()
    {
        try
        {
            TrayStarter.StepAside();
        }
        catch (Exception)
        {
            // then it waits
        }
    }

    // this service is stopped by it, and msiexec starts the new one
    private static void Install(string msi)
    {
        // after a rollback Windows Installer can have this very MSI already, then its files go in again
        var isInstalled = Removal.ProductCode() is { } installed && installed == Removal.ProductCode(msi);
        var again = isInstalled ? " REINSTALL=ALL REINSTALLMODE=amus" : "";
        WindowsTool.StartInstaller($"/i \"{msi}\"{again} /qn /norestart /l*v \"{LogFile}\"");
    }

    // older clients kept theirs one folder up
    private static void DeleteOld()
    {
        Directory.CreateDirectory(Folder.Updates);
        var here = Directory.GetFiles(Folder.Updates, "*.msi");
        var above = Directory.GetFiles(Folder.Data, "RabbidLab-Client-*.msi");
        foreach (var msi in here.Concat(above))
        {
            try
            {
                File.Delete(msi);
            }
            catch (Exception e) when (Errors.IsNoAccess(e))
            {
                // an install still has it open
            }
        }
    }
}
