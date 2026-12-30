using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using Microsoft.Win32;

namespace RabbidLab.Setup;

/// <summary>Microsoft Defender's attack surface reduction (ASR) rules, and Rabbid Lab's exclusions from them</summary>
internal static class Defender
{
    /// <summary>who sets this computer's rules</summary>
    public sealed class Policy
    {
        /// <summary>Intune or Group Policy, null when it's set on the computer itself</summary>
        public string ManagedBy;

        /// <summary>a policy can tell Defender to ignore exclusions made here</summary>
        public bool LocalExclusionsCount = true;
    }

    /// <summary>the program folder, and the folder the console unpacks updates in</summary>
    public static string[] ExclusionPaths(string folder) => new[] { folder.TrimEnd('\\'), Path.Combine(Edition.DataDir, "Updates") };

    /// <summary>true when a rule would stop the service and an exclusion made here helps</summary>
    public static bool WouldBlock(string folder)
    {
        var policy = ReadPolicy();
        if (!policy.LocalExclusionsCount)
        {
            return false;
        }

        // the first line is the number of rules, the second the exclusions
        const string script = "$p = Get-MpPreference; @($p.AttackSurfaceReductionRules_Ids | Where-Object { $_ }).Count; "
            + "@($p.AttackSurfaceReductionOnlyExclusions | Where-Object { $_ -and $_ -notlike 'N/A*' }) -join '|'";
        var lines = AskPowerShell(script);
        var hasRules = policy.ManagedBy != null || (lines.Length > 0 && int.TryParse(lines[0].Trim(), out var rules) && rules > 0);
        var excluded = lines.Length > 1 ? lines[1].Split('|') : new string[0];
        var program = folder.TrimEnd('\\');
        return hasRules && !excluded.Any(path => string.Equals(path.TrimEnd('\\'), program, StringComparison.OrdinalIgnoreCase));
    }

    public static Policy ReadPolicy()
    {
        var policy = new Policy();
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var intune = machine.OpenSubKey(@"SOFTWARE\Microsoft\PolicyManager\current\device\Defender");
            using var groupPolicy = machine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows Defender");
            using var groupPolicyRules = groupPolicy?.OpenSubKey(@"Windows Defender Exploit Guard\ASR");

            if (intune?.GetValue("AttackSurfaceReductionRules") != null
                || intune?.GetValue("AttackSurfaceReductionRules_ProviderSet") != null)
            {
                policy.ManagedBy = "Intune";
            }
            else if (IsOne(groupPolicyRules?.GetValue("ExploitGuard_ASR_Rules")))
            {
                policy.ManagedBy = "Group Policy";
            }

            var ignoresLocal = IsOne(groupPolicy?.GetValue("DisableLocalAdminMerge")) || IsOne(intune?.GetValue("DisableLocalAdminMerge"));
            policy.LocalExclusionsCount = !ignoresLocal;
        }
        catch (Exception e) when (e is SecurityException || e is UnauthorizedAccessException || e is IOException)
        {
            // unreadable, treated as a computer that sets its own
        }

        return policy;
    }

    /// <summary>adds the exclusions and waits until Defender has them, it still blocks for a few seconds</summary>
    public static bool AllowBeforeStart(string folder, SetupLog log)
    {
        var since = DateTime.UtcNow;
        try
        {
            AddExclusions(folder, log);
        }
        catch (Exception e) when (e is InvalidOperationException || e is Win32Exception)
        {
            log.Write("Couldn't add the Microsoft Defender exclusion, so the service may be blocked: " + e.Message.Trim());
            return false;
        }

        var until = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < until && !HasLoggedExclusion(folder.TrimEnd('\\'), since))
        {
            Thread.Sleep(300);
        }

        return true;
    }

    public static void AddExclusions(string folder, SetupLog log)
    {
        var paths = ExclusionPaths(folder);
        var command = "Add-MpPreference -AttackSurfaceReductionOnlyExclusions " + SystemCommand.PowerShellList(paths);
        SystemCommand.Run(log, SystemCommand.PowerShell, $"-NoProfile -NonInteractive -Command \"{command}\"");
        log.Write($"Excluded {string.Join(" and ", paths)} from the attack surface reduction rules of Microsoft Defender on this computer.");
    }

    /// <summary>throws when Defender refuses</summary>
    public static void RemoveExclusions(string folder)
    {
#if PREVIEW
        throw new InvalidOperationException("This is a preview build of Setup. It does not change Microsoft Defender.");
#else
        // older versions excluded the exe by itself
        var paths = ExclusionPaths(folder).Concat(new[] { ProgramFolder.Server(folder) }).ToArray();
        var command = "Remove-MpPreference -AttackSurfaceReductionOnlyExclusions " + SystemCommand.PowerShellList(paths);
        var result = SystemCommand.Launch(SystemCommand.PowerShell, $"-NoProfile -NonInteractive -Command \"{command}\"");
        if (result.Code != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }
#endif
    }

    private static bool IsOne(object value) => Convert.ToString(value) == "1";

    private static string[] AskPowerShell(string script)
    {
        try
        {
            var output = SystemCommand.Launch(SystemCommand.PowerShell, $"-NoProfile -NonInteractive -Command \"{script}\"").Output;
            return output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
        {
            return new string[0];
        }
    }

    private static bool HasLoggedExclusion(string folder, DateTime since)
    {
        var isLogged = false;
        var milliseconds = (long) (DateTime.UtcNow - since).TotalMilliseconds + 2000;
        var query = $"*[System[EventID=5007 and TimeCreated[timediff(@SystemTime) <= {milliseconds}]]]";
        var isReadable = WindowsEvents.Read("Microsoft-Windows-Windows Defender/Operational", query, newestFirst: false, entry =>
        {
            isLogged = WindowsEvents.TextOf(entry).IndexOf(@"ASROnlyExclusions\" + folder, StringComparison.OrdinalIgnoreCase) >= 0;
            return isLogged;
        });

        // no log to watch, so there is nothing to wait for
        return isLogged || !isReadable;
    }
}
