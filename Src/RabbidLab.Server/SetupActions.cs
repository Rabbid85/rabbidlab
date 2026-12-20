namespace RabbidLab.Server;

/// <summary>Steps for setting a computer up (Imaging's setups, and jobs): BitLocker with its recovery key in Active Directory, the power plan, and removing built-in apps.
/// Each is a script the client runs as SYSTEM like any other step, so no client change is needed. Each is a success that changes nothing when the computer is already set that way.</summary>
public static class SetupActions
{
    /// <summary>Turns on BitLocker for the system drive with a TPM protector, after its recovery password is backed up to the computer's object in Active Directory.
    /// The recovery password never goes in the output.</summary>
    public static JobStep BitLocker() => new()
    {
        Title = "Turn on BitLocker", Language = DeviceScripts.PowerShell, Minutes = 5,
        Text = DeviceScripts.Clean("""
            $drive = $env:SystemDrive
            try { $volume = Get-BitLockerVolume -MountPoint $drive -ErrorAction Stop }
            catch { "BitLocker is not available on this computer: $($_.Exception.Message.Trim())"; exit 1 }
            if ($volume.ProtectionStatus -eq 'On' -or $volume.VolumeStatus -in 'FullyEncrypted', 'EncryptionInProgress') { "BitLocker is already on for $drive."; exit 0 }
            $tpm = Get-Tpm
            if (-not $tpm.TpmPresent -or -not $tpm.TpmReady) { 'This computer has no TPM that is ready, so BitLocker was not turned on.'; exit 1 }
            if (-not (Get-CimInstance Win32_ComputerSystem).PartOfDomain) { 'This computer is not joined to a domain, so its recovery key cannot be kept in Active Directory. BitLocker was not turned on.'; exit 1 }
            try {
                Add-BitLockerKeyProtector -MountPoint $drive -RecoveryPasswordProtector -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null
                $id = @((Get-BitLockerVolume -MountPoint $drive).KeyProtector | Where-Object { "$($_.KeyProtectorType)" -eq 'RecoveryPassword' })[-1].KeyProtectorId
                Backup-BitLockerKeyProtector -MountPoint $drive -KeyProtectorId $id -ErrorAction Stop | Out-Null
            } catch { "The recovery key could not be kept in Active Directory, so BitLocker was not turned on: $($_.Exception.Message.Trim())"; exit 1 }
            try { Enable-BitLocker -MountPoint $drive -EncryptionMethod XtsAes256 -UsedSpaceOnly -TpmProtector -SkipHardwareTest -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null }
            catch { "BitLocker could not be turned on: $($_.Exception.Message.Trim())"; exit 1 }
            "BitLocker is turning on for $drive. Its recovery key is kept in Active Directory, on this computer's object."
            """),
    };

    /// <summary>Makes a power plan active: Balanced with sleep and hibernate off while plugged in, or High performance (added from Windows' own scheme when it is hidden).</summary>
    public static JobStep PowerPlan(string? plan) => plan == "high"
        ? new()
        {
            Title = "Set the power plan to High performance", Language = DeviceScripts.PowerShell, Minutes = 2,
            Text = DeviceScripts.Clean("""
                $high = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
                & powercfg.exe /setactive $high 2>$null
                if ($LASTEXITCODE -ne 0) {
                    # Hidden on computers with modern standby: make it from Windows' own scheme, then use that.
                    $made = (& powercfg.exe /duplicatescheme $high) -join ' '
                    if ($made -notmatch '([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})') { 'This computer has no High performance power plan.'; exit 1 }
                    & powercfg.exe /setactive $Matches[1]
                    if ($LASTEXITCODE -ne 0) { "powercfg ended with exit code $LASTEXITCODE."; exit 1 }
                }
                'The power plan is High performance.'
                """),
        }
        : new()
        {
            Title = "Set the power plan to Balanced, never sleep on power", Language = DeviceScripts.PowerShell, Minutes = 2,
            Text = DeviceScripts.Clean("""
                & powercfg.exe /setactive 381b4222-f694-41f0-9685-ff5bb260df2e
                if ($LASTEXITCODE -ne 0) { "powercfg ended with exit code $LASTEXITCODE."; exit 1 }
                & powercfg.exe /change standby-timeout-ac 0
                & powercfg.exe /change hibernate-timeout-ac 0
                'The power plan is Balanced. Plugged in, the computer never sleeps or hibernates.'
                """),
        };

    // Games and consumer apps Windows 10 and 11 come with. Removing them changes nothing else.
    private static readonly string[] Consumer =
    [
        "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingSearch", "Microsoft.GamingApp", "Microsoft.XboxApp", "Microsoft.XboxGamingOverlay", "Microsoft.XboxGameOverlay",
        "Microsoft.XboxSpeechToTextOverlay", "Microsoft.Xbox.TCUI", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.People",
        "Microsoft.WindowsFeedbackHub", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.MicrosoftOfficeHub", "Microsoft.SkypeApp", "Microsoft.WindowsMaps", "Microsoft.Wallet",
        "Microsoft.MixedReality.Portal", "Microsoft.Microsoft3DViewer", "Microsoft.549981C3F5F10", "Clipchamp.Clipchamp", "MicrosoftTeams", "Microsoft.Todos", "Microsoft.PowerAutomateDesktop",
        "MicrosoftCorporationII.MicrosoftFamily", "MicrosoftCorporationII.QuickAssist", "Microsoft.OutlookForWindows", "king.com.CandyCrushSaga", "king.com.CandyCrushSodaSaga", "SpotifyAB.SpotifyMusic",
    ];

    // What is always kept: the Store, App Installer (winget), Windows Security, and what Windows itself needs.
    private static readonly string[] Keep =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI", "Microsoft.WindowsNotepad", "Microsoft.WindowsCalculator",
        "Microsoft.WindowsTerminal", "Microsoft.Windows.Photos", "Microsoft.Paint", "Microsoft.ScreenSketch", "Microsoft.HEIFImageExtension", "Microsoft.HEVCVideoExtension",
        "Microsoft.VP9VideoExtensions", "Microsoft.WebMediaExtensions", "Microsoft.WebpImageExtension", "Microsoft.RawImageExtension", "Microsoft.ApplicationCompatibilityEnhancements",
        "MicrosoftWindows.Client.WebExperience", "Microsoft.WidgetsPlatformRuntime", "Microsoft.StartExperiencesApp", "MicrosoftWindows.CrossDevice",
    ];

    /// <summary>Removes built-in apps for every user and for new users: games and consumer apps, or everything but the Store, App Installer, Windows Security and what Windows needs.</summary>
    public static JobStep RemoveApps(string? set)
    {
        var all = set == "all";
        var list = string.Join(", ", (all ? Keep : Consumer).Select(DeviceScripts.Quote));
        var pick = all
            ? "-not $_.IsFramework -and -not $_.NonRemovable -and $keep -notcontains $_.Name -and $_.SignatureKind -eq 'Store'"
            : "$remove -contains $_.Name";
        var provisioned = all ? "$keep -notcontains $_.DisplayName" : "$remove -contains $_.DisplayName";
        return new()
        {
            Title = all ? "Remove built-in apps, all but the Store and system apps" : "Remove built-in games and consumer apps", Language = DeviceScripts.PowerShell, Minutes = 15,
            Text = DeviceScripts.Clean($$"""
                ${{(all ? "keep" : "remove")}} = @({{list}})
                $gone = @()
                # New users: the copies Windows gives each new profile.
                foreach ($p in @(Get-AppxProvisionedPackage -Online | Where-Object { {{provisioned}} })) {
                    try { Remove-AppxProvisionedPackage -Online -PackageName $p.PackageName -ErrorAction Stop | Out-Null; $gone += $p.DisplayName }
                    catch { "Could not remove $($p.DisplayName) for new users: $($_.Exception.Message.Trim())" }
                }
                # Everyone who has signed in already.
                foreach ($p in @(Get-AppxPackage -AllUsers | Where-Object { {{pick}} })) {
                    try { Remove-AppxPackage -Package $p.PackageFullName -AllUsers -ErrorAction Stop; $gone += $p.Name }
                    catch { "Could not remove $($p.Name): $($_.Exception.Message.Trim())" }
                }
                $gone = @($gone | Sort-Object -Unique)
                if ($gone.Count -eq 0) { 'None of these apps are on this computer.' } else { "Removed $($gone.Count): $($gone -join ', ')." }
                """),
        };
    }
}
