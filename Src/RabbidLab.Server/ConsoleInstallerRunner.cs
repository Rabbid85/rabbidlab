using System.ComponentModel;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>runs a downloaded installer, and when Windows won't have it looks up who blocked it and what to allow</summary>
public sealed class ConsoleInstallerRunner(InstallerRunner runner) : IInstallerRunner
{
    private const int AccessDenied = 5;
    private const int VirusInfected = 225;
    private const int VirusDeleted = 226;
    private const int BlockedByPolicy = 1260;
    private const int BlockedByAppControl = 4551;

    private const string DefenderLog = "Microsoft-Windows-Windows Defender/Operational";
    private const string AppLockerLog = "Microsoft-Windows-AppLocker/EXE and DLL";
    private const string AppControlLog = "Microsoft-Windows-CodeIntegrity/Operational";
    private const string DefenderPolicy = @"SOFTWARE\Policies\Microsoft\Windows Defender";

    // attack surface reduction rules that stop a program from starting
    private static readonly Dictionary<string, string> RuleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["01443614-cd74-433a-b99e-2ecdc07bfc25"] = "Block executable files from running unless they meet a prevalence, age, or trusted list criterion",
        ["c1db55ab-c21a-4637-bb3f-a12568109d35"] = "Use advanced protection against ransomware",
        ["c0033c00-d16d-4114-a5a0-dc9b3a7d2ceb"] = "Block use of copied or impersonated system tools",
    };

    public void Run(string installer, string log)
    {
        try
        {
            runner.Run(installer, log);
        }
        catch (Win32Exception e) when (OperatingSystem.IsWindows() && IsBlock(e.NativeErrorCode))
        {
            // whatever blocked it writes that down a moment later
            Thread.Sleep(1500);
            throw new InstallerBlockedException(WhoBlocked(installer), e);
        }
    }

    private static bool IsBlock(int error) =>
        error is AccessDenied or VirusInfected or VirusDeleted or BlockedByPolicy or BlockedByAppControl;

    [SupportedOSPlatform("windows")]
    private static string WhoBlocked(string installer)
    {
        var file = Path.GetFileName(installer);
        var allow = $"{Path.GetDirectoryName(installer)} (the update download folder) and {Environment.ProcessPath} (the installed program)";
        if (Logged(DefenderLog, "EventID=1121", file) is { } entry)
        {
            return BlockedByRule(installer, entry, allow);
        }

        if (Logged(DefenderLog, "EventID=1116 or EventID=1117", file) is not null)
        {
            return $"Microsoft Defender Antivirus reported the installer ({installer}) as a threat. The installer has a valid Rabbid Lab release signature, so this is a false positive. Allow it in Windows Security > Virus & threat protection > Protection history, then select Try again.";
        }

        if (Logged(AppLockerLog, "EventID=8004", file) is not null)
        {
            return $"AppLocker on this computer blocked the installer ({installer}). Allow {allow} in the AppLocker executable rules, then select Try again.";
        }

        if (Logged(AppControlLog, "EventID=3077 or EventID=3033 or EventID=3034", file) is not null)
        {
            return $"Windows Defender Application Control on this computer blocked the installer ({installer}). Allow {allow} in the Application Control policy, then select Try again.";
        }

        return $"Windows blocked the installer ({installer}). Microsoft Defender, AppLocker and Application Control recorded no block, so other security software on this computer most likely blocked it. Allow {allow} in that software, then select Try again.";
    }

    [SupportedOSPlatform("windows")]
    private static string BlockedByRule(string installer, string entry, string allow)
    {
        var id = Regex.Match(entry, @"\bID:\s*([0-9A-Fa-f-]{36})").Groups[1].Value;
        var rule = RuleNames.TryGetValue(id, out var name) ? $"“{name}”" : id;
        var blocked = $"Microsoft Defender blocked the installer ({installer}) with the attack surface reduction rule {rule}."
            + " This rule blocks programs that few computers run yet, such as a new release.";
        if (RulesManagedBy() is { } manager)
        {
            return $"{blocked} These rules are managed by {manager}. Add {allow} to the attack surface reduction exclusions, then select Try again.";
        }

        var command = $"Add-MpPreference -AttackSurfaceReductionOnlyExclusions '{Path.GetDirectoryName(installer)}', '{Environment.ProcessPath}'";
        return $"{blocked} To allow {Product.Title} to update on this computer, run  {command}  in PowerShell as an administrator, then select Try again.";
    }

    /// <summary>what a Windows log says about the file in the last two minutes, null when it doesn't</summary>
    [SupportedOSPlatform("windows")]
    private static string? Logged(string logName, string ids, string file)
    {
        var recent = $"*[System[({ids}) and TimeCreated[timediff(@SystemTime) <= 120000]]]";
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(logName, PathType.LogName, recent) { ReverseDirection = true });
            for (var entry = reader.ReadEvent(); entry is not null; entry = reader.ReadEvent())
            {
                using (entry)
                {
                    var text = Describe(entry);
                    if (text.Contains(file, StringComparison.OrdinalIgnoreCase))
                    {
                        return text;
                    }
                }
            }
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException)
        {
            // this computer doesn't have that log, or we can't read it
        }

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static string Describe(EventRecord entry)
    {
        try
        {
            return entry.FormatDescription() ?? "";
        }
        catch (EventLogException)
        {
            return "";
        }
    }

    /// <summary>null when this computer manages them itself</summary>
    [SupportedOSPlatform("windows")]
    private static string? RulesManagedBy()
    {
        try
        {
            using var intune = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\PolicyManager\current\device\Defender");
            if (intune?.GetValue("AttackSurfaceReductionRules") is not null
                || intune?.GetValue("AttackSurfaceReductionRules_ProviderSet") is not null)
            {
                return "Intune";
            }

            using var rules = Registry.LocalMachine.OpenSubKey($@"{DefenderPolicy}\Windows Defender Exploit Guard\ASR");
            if (Convert.ToInt32(rules?.GetValue("ExploitGuard_ASR_Rules") ?? 0) == 1)
            {
                return "Group Policy";
            }

            // exclusions made on this computer don't count then
            using var policy = Registry.LocalMachine.OpenSubKey(DefenderPolicy);
            var ignoresLocal = Convert.ToInt32(policy?.GetValue("DisableLocalAdminMerge") ?? 0) == 1;
            return ignoresLocal ? "your organization's Defender policy" : null;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
