namespace RabbidLab.Server;

/// <summary>writes the boot media to a USB drive, on the computer the drive is in</summary>
internal static class UsbScript
{
    /// <summary>both means a partition for each boot manager. It checks the drive again there before it erases anything</summary>
    public static JobStep Step(string drive, long size, bool both, BootDownload media) => new()
    {
        Title = $"Make a USB drive on {drive}",
        Language = DeviceScripts.PowerShell,
        Minutes = 60,
        Text = DeviceScripts.Clean($$"""
            $ErrorActionPreference = 'Stop'
            $letter = '{{drive[0]}}'
            $volume = Get-Volume -DriveLetter $letter -ErrorAction SilentlyContinue
            $partition = Get-Partition -DriveLetter $letter -ErrorAction SilentlyContinue
            if (-not $volume -or -not $partition) { "{{drive}} is not on this computer now. Nothing was erased."; exit 1 }
            $disk = $partition | Get-Disk
            if ($disk.BusType -ne 'USB' -or $disk.IsBoot -or $disk.IsSystem) { "{{drive}} is not a USB drive. Nothing was erased."; exit 1 }
            if ([long]$volume.Size -ne {{size}}) { "{{drive}} is not the drive that was picked. Nothing was erased."; exit 1 }
            $both = {{(both ? "$true" : "$false")}}
            if ($disk.Size -lt 3GB) { "{{drive}} is too small. Use a USB drive of 4 GB or more. Nothing was erased."; exit 1 }
            if ($both -and $volume.DriveType -eq 'Removable' -and [Environment]::OSVersion.Version.Build -lt 15063) { 'Windows on this computer cannot make two partitions on a USB drive. Use a computer with Windows 10 version 1703 or later. Nothing was erased.'; exit 1 }
            function Copy-Media([string]$to, [bool]$new) {
                robocopy "${from}:\" "${to}:\" /e /r:2 /w:2 /njh /njs /ndl /nfl /np | Out-Null
                if ($LASTEXITCODE -ge 8) { throw "Copying the files failed (robocopy $LASTEXITCODE)." }
                if ($new) {
                    foreach ($f in 'EFI\Boot\bootx64.efi', 'EFI\Microsoft\Boot\bootmgfw.efi') {
                        if (Test-Path "${to}:\$f") { attrib -r "${to}:\$f" }
                        Copy-Item "${to}:\EFI\RabbidLab\bootmgfw-2023.efi" "${to}:\$f" -Force
                    }
                }
                if (-not (Test-Path "${to}:\EFI\Boot\bootx64.efi") -or -not (Test-Path "${to}:\sources\boot.wim")) { throw 'Files are missing on the USB drive.' }
            }
            {{BootOnce.TrustAnyServer}}
            $iso = Join-Path $env:TEMP 'RabbidLab-Imaging.iso'
            $image = $null
            try {
                {{BootOnce.TryServers(media, "media", "$iso")}}
                if (-not $got) { "The boot media could not be downloaded: $why Nothing was erased."; exit 1 }
                if ((Get-FileHash $iso -Algorithm SHA256).Hash -ne '{{media.Hash}}') { 'The boot media did not download correctly. Nothing was erased.'; exit 1 }
                'Downloaded the boot media.'
                $disk | Clear-Disk -RemoveData -RemoveOEM -Confirm:$false
                if ((Get-Disk -Number $disk.Number).PartitionStyle -eq 'RAW') { Initialize-Disk -Number $disk.Number -PartitionStyle MBR }
                $free = (Get-Disk -Number $disk.Number).LargestFreeExtent - 16MB
                if ($both) { $free = [Math]::Min($free / 2, 4GB) }
                $most = [long]([Math]::Floor([Math]::Min($free, 31GB) / 1MB) * 1MB)
                New-Partition -DiskNumber $disk.Number -Size $most -DriveLetter $letter | Format-Volume -FileSystem FAT32 -NewFileSystemLabel 'RABBIDLAB' -Confirm:$false | Out-Null
                if ($both) {
                    $second = New-Partition -DiskNumber $disk.Number -Size $most -AssignDriveLetter
                    $second | Format-Volume -FileSystem FAT32 -NewFileSystemLabel 'RABBID2023' -Confirm:$false | Out-Null
                    $other = (Get-Partition -DiskNumber $disk.Number -PartitionNumber $second.PartitionNumber).DriveLetter
                }
                if ((Get-Disk -Number $disk.Number).PartitionStyle -eq 'MBR') { Set-Partition -DriveLetter $letter -IsActive $true -ErrorAction SilentlyContinue }
                'Erased the drive and formatted it.'
                $image = Mount-DiskImage -ImagePath $iso -PassThru
                $from = ($image | Get-Volume).DriveLetter
                Copy-Media $letter (-not $both)
                if ($both) { Copy-Media $other $true }
                'The USB drive is ready.'
                exit 0
            } catch {
                "$($_.Exception.Message)"
                exit 1
            } finally {
                if ($image) { Dismount-DiskImage -ImagePath $iso | Out-Null }
                Remove-Item $iso -Force -ErrorAction SilentlyContinue
            }
            """),
    };
}
