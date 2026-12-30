namespace RabbidLab.Server;

/// <summary>what runs on the reference computer. Nothing on it changes until every check passes</summary>
internal static class CaptureScript
{
    /// <summary>checks, boot image, Sysprep, then one restart into Rabbid Lab imaging</summary>
    public static JobStep Step(string name, BootDownload image, string token) => new()
    {
        Title = $"Prepare the image {name}",
        Language = DeviceScripts.PowerShell,
        Minutes = 120,
        Text = DeviceScripts.Clean($$"""
            $ErrorActionPreference = 'Stop'
            $folder = "$env:SystemDrive\RabbidLabCapture"
            function Stop-Here([string]$why) { "$why Nothing was changed."; exit 1 }
            {{BootOnce.Checks("This is a server. Images are captured from Windows 10 and Windows 11.")}}
            $locked = $true
            try { $locked = "$((Get-BitLockerVolume -MountPoint $env:SystemDrive).VolumeStatus)" -ne 'FullyDecrypted' } catch { $locked = "$(manage-bde.exe -status $env:SystemDrive | Out-String)" -notmatch '\s0[.,]0\s?%' }
            if ($locked) { Stop-Here "BitLocker is on for $env:SystemDrive. Turn it off and wait until the drive is decrypted." }
            $disk = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$env:SystemDrive'"
            $needs = ($disk.Size - $disk.FreeSpace) * 0.7 + 3GB
            if ($disk.FreeSpace -lt $needs) { Stop-Here ('The image needs {0:N0} GB free on {1} while it is captured, and {2:N0} GB is free.' -f ($needs / 1GB), $env:SystemDrive, ($disk.FreeSpace / 1GB)) }
            $changed = $false
            try {
                {{BootOnce.Download(image)}}
                [IO.File]::WriteAllText("$folder\capture.json", '{"token":"{{token}}"}')
                'Downloaded the boot image. Running Sysprep.'
                $changed = $true
                reagentc.exe /disable | Out-Null # puts the recovery environment on the drive, so the image has it
                Remove-Item "$env:windir\System32\Sysprep\Panther\setuperr.log" -ErrorAction SilentlyContinue
                Start-Process "$env:windir\System32\Sysprep\sysprep.exe" -ArgumentList '/generalize /oobe /quit /quiet' -Wait
                $state = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Setup\State').ImageState
                if ($state -ne 'IMAGE_STATE_GENERALIZE_RESEAL_TO_OOBE') {
                    $said = Get-Content "$env:windir\System32\Sysprep\Panther\setuperr.log" -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Error' } | Select-Object -First 3
                    throw "Sysprep did not finish: $(if ($said) { ($said -replace '^.*?SYSPRP\s*', '') -join ' ' } else { "Windows is in the state $state." })"
                }
                'Sysprep finished.'
                {{BootOnce.Restart("RabbidLabCapture", "Rabbid Lab is capturing an image of this computer.")}}
                exit 0
            } catch {
                Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
                "$($_.Exception.Message)$(if (-not $changed) { ' Nothing was changed.' })"
                exit 1
            }
            """),
    };
}
