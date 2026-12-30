using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RabbidLab.Setup;

/// <summary>the steps for each thing that can keep the service from starting</summary>
public static class StartFixes
{
    private const string PrevalenceRule = "01443614-cd74-433a-b99e-2ecdc07bfc25";
    private const string TryAgain = "Select Try again.";
    private const string RunCommand = "Alternatively, run the following command. It performs the same actions.";
    private const string ApplyPolicy = "Run the following command on this computer. It applies the policy and starts the Rabbid Lab service.";
    private const string ApplyPolicyCommand = "gpupdate /force; Start-Service " + Edition.Id;
    private const string StartIt = "open " + Edition.Name + " from the Start menu, or run Start-Service " + Edition.Id + " in PowerShell.";

    private static readonly Dictionary<string, string> DefenderRules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [PrevalenceRule] = "Block executable files from running unless they meet a prevalence, age, or trusted list criterion",
        ["c1db55ab-c21a-4637-bb3f-a12568109d35"] = "Use advanced protection against ransomware",
        ["d1e49aac-8f56-4280-b9ba-993a6d77406c"] = "Block process creations originating from PSExec and WMI commands",
        ["e6db77e5-3df2-4cf1-b95a-636979351e5b"] = "Block persistence through WMI event subscription",
        ["c0033c00-d16d-4114-a5a0-dc9b3a7d2ceb"] = "Block use of copied or impersonated system tools",
        ["a8f5898e-1dc8-49a9-9878-85004b8a61e6"] = "Block Webshell creation for Servers",
        ["9e6c4e1f-7d60-472f-ba1a-a39ef669e4b2"] = "Block credential stealing from the Windows local security authority subsystem",
        ["56a863a9-875e-4185-98a7-b882c64b5ce5"] = "Block abuse of exploited vulnerable signed drivers",
    };

    public static StartFix For(StartProblem problem)
    {
        switch (problem.BlockedBy)
        {
            case BlockedBy.DefenderRule:
                // excluded and that counts here, Defender just hasn't caught up yet
                return problem.WasExcluded && problem.LocalExclusionsCount ? DefenderNotReady() : DefenderRule(problem);
            case BlockedBy.DefenderAntivirus:
                return DefenderAntivirus(problem);
            case BlockedBy.AppLocker:
                return AppLocker(problem);
            case BlockedBy.ApplicationControl:
                return ApplicationControl(problem);
            case BlockedBy.Crash:
                return Crash(problem);
            case BlockedBy.NoAnswer:
                return NoAnswer(problem);
            case BlockedBy.ExclusionRefused:
                return ExclusionRefused(problem);
            case BlockedBy.WindowsError:
                return WindowsError(problem);
            default:
                return OtherSecuritySoftware(problem);
        }
    }

    private static StartFix DefenderNotReady()
    {
        var fix = new StartFix
        {
            Title = "The Rabbid Lab service did not start",
            Summary = "Setup added the Defender exclusion, but Defender still blocked the service. New exclusions can take a few seconds to apply.",
        };
        OfferTryAgain(fix);
        fix.Steps.Add(TryAgain);
        fix.Steps.Add("If the service still does not start, restart the computer, and then " + StartIt);
        return fix;
    }

    private static StartFix DefenderRule(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "Microsoft Defender blocked Rabbid Lab",
            Summary = problem.WasExcluded
                ? "Setup added an exclusion, but Defender still blocked Rabbid Lab. This computer's Defender policy ignores locally configured exclusions."
                : "Rabbid Lab was installed, but Microsoft Defender blocked it from running. " + RuleInWords(problem.Rule),
        };

        if (problem.LocalExclusionsCount)
        {
            AddLocalExclusionSteps(fix, problem);
        }
        else if (problem.ManagedBy == "Intune")
        {
            AddIntuneSteps(fix, problem);
        }
        else if (problem.ManagedBy == "Group Policy")
        {
            AddGroupPolicySteps(fix, problem);
        }
        else
        {
            fix.Summary += " This computer's Defender rules are managed centrally, so the exclusion must be added there.";
            fix.Steps.Add($"Ask your Microsoft Defender administrator to exclude {FolderOf(problem)} from the attack surface reduction rules.");
            fix.Steps.Add("After the policy is applied to this computer, " + StartIt);
        }

        return fix;
    }

    private static string RuleInWords(string rule)
    {
        if (string.Equals(rule, PrevalenceRule, StringComparison.OrdinalIgnoreCase))
        {
            return "An attack surface reduction rule blocks programs that do not meet a prevalence, age or trusted list criterion, and newly installed programs do not meet it.";
        }

        return rule != null && DefenderRules.TryGetValue(rule, out var name)
            ? $"The attack surface reduction rule “{name}” blocked the service."
            : "An attack surface reduction rule blocked the service.";
    }

    private static void AddLocalExclusionSteps(StartFix fix, StartProblem problem)
    {
        fix.CanAllow = true;
        fix.Steps.Add("Select Allow in Microsoft Defender. Setup adds an exclusion for Rabbid Lab on this computer only, and then starts the service.");
        fix.Steps.Add(RunCommand);
        if (problem.ManagedBy != null)
        {
            fix.Steps.Add($"This computer receives its Defender rules from {problem.ManagedBy}. To allow Rabbid Lab on other computers, add {FolderOf(problem)} to the attack surface reduction exclusions in {problem.ManagedBy}.");
        }

        OfferCommand(fix, AllowCommand(problem));
    }

    private static void AddIntuneSteps(StartFix fix, StartProblem problem)
    {
        fix.Summary += " This computer's Defender rules are managed by Intune, so the exclusion must be added in Intune.";
        fix.Steps.Add("In the Intune admin center, go to Endpoint security > Attack surface reduction and open the policy for this computer.");
        fix.Steps.Add($"Add {FolderOf(problem)} under Attack Surface Reduction Only Exclusions, and then select Save.");
        fix.Steps.Add("Sync this computer: Settings > Accounts > Access work or school > your account > Info > Sync.");
        fix.Steps.Add("Then " + StartIt);
    }

    private static void AddGroupPolicySteps(StartFix fix, StartProblem problem)
    {
        fix.Summary += " This computer's Defender rules are managed by Group Policy, so the exclusion must be added in the GPO.";
        fix.Steps.Add("In Group Policy Management, edit the GPO that sets this computer's attack surface reduction rules.");
        fix.Steps.Add("Go to Computer Configuration > Policies > Administrative Templates > Windows Components > Microsoft Defender Antivirus > Microsoft Defender Exploit Guard > Attack Surface Reduction, and open Exclude files and paths from Attack Surface Reduction Rules.");
        fix.Steps.Add($"Select Enabled, and then select Show. Add {FolderOf(problem)} as the value name with 0 as the value, and then select OK twice.");
        fix.Steps.Add(ApplyPolicy);
        OfferCommand(fix, ApplyPolicyCommand);
    }

    private static StartFix DefenderAntivirus(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "Microsoft Defender Antivirus blocked Rabbid Lab",
            Summary = "Microsoft Defender Antivirus detected RabbidLab.Server.exe as a threat and blocked it. If you downloaded Setup from the Rabbid Lab releases on GitHub, this is a false positive.",
        };
        fix.Steps.Add("Open Windows Security > Virus & threat protection > Protection history, select the entry for RabbidLab.Server.exe, and then select Actions > Allow on device.");
        fix.Steps.Add("Run Setup again to restore any files that Defender removed.");
        fix.Steps.Add("Report the false positive at microsoft.com/wdsi/filesubmission to prevent the same detection on other computers.");
        OfferHash(fix, problem);
        return fix;
    }

    private static StartFix AppLocker(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "AppLocker blocked Rabbid Lab",
            Summary = $"AppLocker on this computer does not allow {problem.Server} to run.",
        };
        fix.Steps.Add("Open the AppLocker policy for this computer in Local Security Policy, or edit its GPO in Group Policy Management.");
        fix.Steps.Add("Go to Security Settings > Application Control Policies > AppLocker > Executable Rules, and select Create New Rule.");
        fix.Steps.Add($"Select Allow and Everyone, and then select Path. Enter {FolderOf(problem)}\\* and select Create.");
        fix.Steps.Add(ApplyPolicy);
        OfferCommand(fix, ApplyPolicyCommand);
        return fix;
    }

    private static StartFix ApplicationControl(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "Application Control blocked Rabbid Lab",
            Summary = $"This computer's Windows Defender Application Control policy does not allow {problem.Server} to run.",
        };
        fix.Steps.Add($"Ask your Application Control administrator to allow Rabbid Lab by its folder path, {FolderOf(problem)}, or by the hash below.");
        fix.Steps.Add("After the updated policy is applied to this computer, " + StartIt);
        OfferHash(fix, problem);
        return fix;
    }

    private static StartFix Crash(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "The Rabbid Lab service stopped unexpectedly",
            Summary = problem.Error != null
                ? $"The service started and then stopped with this error: {problem.Error}"
                : "The service started and then stopped. Windows did not record a reason.",
        };
        OfferTryAgain(fix);

        var portInUse = Regex.Match(problem.Error ?? "", @":(\d+): address already in use");
        if (portInUse.Success)
        {
            fix.Steps.Add($"Port {portInUse.Groups[1].Value} is in use by another program. Close that program, or run Setup again and select a different port.");
        }

        fix.Steps.Add(TryAgain);
        fix.Steps.Add("If the service keeps stopping, view the setup log, or check Event Viewer > Windows Logs > Application for .NET Runtime errors.");
        return fix;
    }

    private static StartFix NoAnswer(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "Rabbid Lab is not responding",
            Summary = $"The service is running, but it does not respond on port {problem.Error}.",
        };
        OfferTryAgain(fix);
        fix.Steps.Add(TryAgain);
        fix.Steps.Add("If the service still does not respond, restart it with the following command.");
        OfferCommand(fix, "Restart-Service " + Edition.Id);
        return fix;
    }

    private static StartFix ExclusionRefused(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "Could not add the Defender exclusion",
            Summary = $"Microsoft Defender rejected the exclusion: {problem.Error}",
            CanAllow = true,
            AllowText = "Try again",
        };
        fix.Steps.Add(TryAgain);
        fix.Steps.Add(RunCommand);
        OfferCommand(fix, AllowCommand(problem));
        return fix;
    }

    private static StartFix WindowsError(StartProblem problem)
    {
        var fix = new StartFix { Summary = $"Windows could not start the service: {problem.Error}." };
        fix.Steps.Add("Check Event Viewer > Windows Logs > System for Service Control Manager errors about Rabbid Lab.");
        fix.Steps.Add("Resolve the reported error, and then " + StartIt);
        return fix;
    }

    private static StartFix OtherSecuritySoftware(StartProblem problem)
    {
        var fix = new StartFix
        {
            Title = "Security software blocked Rabbid Lab",
            Summary = $"Windows was denied access when it tried to run {problem.Server}, but Microsoft Defender, AppLocker and Application Control did not log a block. Other security software, such as an endpoint protection product, most likely blocked it.",
        };
        fix.Steps.Add("In the management console of that product (for example, CrowdStrike Falcon, SentinelOne, Sophos or Trend Micro), find the block event for RabbidLab.Server.exe on this computer.");
        fix.Steps.Add($"Allow the program by its path, {problem.Server}, or by the hash below.");
        fix.Steps.Add("Then " + StartIt);
        OfferHash(fix, problem);
        return fix;
    }

    private static string FolderOf(StartProblem problem) => Path.GetDirectoryName(problem.Server);

    private static string AllowCommand(StartProblem problem)
    {
        var paths = Defender.ExclusionPaths(FolderOf(problem)).Select(path => "\"" + path + "\"");
        return $"Add-MpPreference -AttackSurfaceReductionOnlyExclusions {string.Join(", ", paths)}; Start-Service {Edition.Id}";
    }

    private static void OfferTryAgain(StartFix fix)
    {
        fix.CanAllow = true;
        fix.AllowText = "Try again";
        fix.Retry = true;
    }

    private static void OfferCommand(StartFix fix, string command)
    {
        fix.CopyLabel = "Run in PowerShell as administrator";
        fix.CopyText = command;
    }

    private static void OfferHash(StartFix fix, StartProblem problem)
    {
        if (problem.Hash != null)
        {
            fix.CopyLabel = "SHA-256 hash of RabbidLab.Server.exe";
            fix.CopyText = problem.Hash;
        }
    }
}
