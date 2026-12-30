namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] SecurityScripts =>
    [
        new("defender-scan", "Microsoft Defender scan")
        {
            About = "Updates Microsoft Defender, then scans the computer.",
            Minutes = 60,
            Options = [Pick("scan", "Scan", ["Quick scan", "Full scan"], 60, 240)],
            Body = """
                Update-MpSignature
                Start-MpScan -ScanType $(if ($scan -eq 'Full scan') { 'FullScan' } else { 'QuickScan' })
                Get-MpComputerStatus | Format-List AntivirusSignatureLastUpdated, QuickScanEndTime, FullScanEndTime
                $threats = @(Get-MpThreatDetection | Where-Object { $_.InitialDetectionTime -gt (Get-Date).AddDays(-1) })
                "Threats found in the last day: $($threats.Count)"
                """,
        },
        new("update-defender", "Update Microsoft Defender")
        {
            About = "Gets the newest security intelligence.",
            Minutes = 15,
            Body = """
                Update-MpSignature -ErrorAction Stop
                Get-MpComputerStatus | Format-List AntivirusSignatureVersion, AntivirusSignatureLastUpdated
                """,
        },
        new("firewall-on", "Turn on Windows Firewall")
        {
            About = "Turns on the firewall for the networks you select.",
            Options = [Ticks("networks", "Networks", ["Domain", "Private", "Public"], "Domain", "Private", "Public")],
            Body = """
                Set-NetFirewallProfile -Profile $networks -Enabled True -ErrorAction Stop
                Get-NetFirewallProfile | Format-Table Name, Enabled -AutoSize
                """,
        },
        new("local-admins", "Local administrators")
        {
            About = "Lists the members of the local Administrators group.",
            Body = """
                Get-LocalGroupMember -SID 'S-1-5-32-544' | Format-Table Name, ObjectClass, PrincipalSource -AutoSize
                """,
        },
        new("bitlocker-status", "BitLocker status")
        {
            About = "Lists each drive and whether it is encrypted. Read-only.",
            Body = """
                if (-not (Get-Command Get-BitLockerVolume -ErrorAction SilentlyContinue)) { 'BitLocker is not installed on this computer.'; exit 0 }
                Get-BitLockerVolume | Format-Table MountPoint, VolumeStatus, ProtectionStatus, EncryptionPercentage, @{n='Protectors';e={$_.KeyProtector.KeyProtectorType -join ', '}} -AutoSize |
                    Out-String -Width 200
                """,
        },
        new("failed-sign-ins", "Failed sign-ins")
        {
            About = "Lists failed sign-ins with the account and where they came from, newest first, up to 200. Read-only.",
            Options = [Hours("From the last", 24)],
            Body = """
                try {
                    $found = @(Get-WinEvent -FilterHashtable @{ LogName = 'Security'; Id = 4625; StartTime = (Get-Date).AddHours(-$hours) } -MaxEvents 200 -ErrorAction Stop)
                } catch {
                    if ($_.FullyQualifiedErrorId -like 'NoMatchingEventsFound*') { "No failed sign-ins in the last $(if ($hours -eq 1) { "hour" } else { "$hours hours" })."; exit 0 }
                    "The Security log could not be read: $($_.Exception.Message)"; exit 1
                }
                $found | ForEach-Object {
                    $data = @{}
                    foreach ($d in ([xml]$_.ToXml()).Event.EventData.Data) { $data[$d.Name] = $d.'#text' }
                    [pscustomobject]@{ Time = $_.TimeCreated; Account = "$($data.TargetDomainName)\$($data.TargetUserName)"; From = $data.WorkstationName; Address = $data.IpAddress; Type = $data.LogonType }
                } | Format-Table -AutoSize | Out-String -Width 200
                """,
        },
    ];

    private static BuiltIn[] UserScripts =>
    [
        new("signed-in", "Signed-in users")
        {
            About = "Lists users signed in locally or over Remote Desktop.",
            Language = DeviceScripts.Command,
            Body = """
                quser 2>nul
                if errorlevel 1 echo Nobody is signed in.
                exit /b 0
                """,
        },
        new("sign-out-disconnected", "Sign out disconnected users")
        {
            About = "Signs out users who disconnected and have not come back. Unsaved work in their programs is lost.",
            Options = [Hours("Disconnected for", 8)],
            Body = """
                $out = 0
                # A disconnected session has no session name, so its number comes right after the user. Idle time is minutes, h:mm or days+h:mm.
                foreach ($line in & quser.exe 2>$null) {
                    if ($line -notmatch '^.(\S.*?)\s{2,}(\d+)\s+\S+\s+((?:(\d+)\+)?(?:(\d+):)?(\d+))\s') { continue }
                    $user = $Matches[1]
                    $id = $Matches[2]
                    $idle = [int]$Matches[4] * 24 + [int]$Matches[5] + [int]$Matches[6] / 60
                    if ($idle -lt $hours) { continue }
                    & logoff.exe $id
                    if ($LASTEXITCODE -eq 0) { "$user was signed out."; $out++ } else { "$user could not be signed out." }
                }
                "Signed out $out user(s)."
                exit 0
                """,
        },
    ];
}
