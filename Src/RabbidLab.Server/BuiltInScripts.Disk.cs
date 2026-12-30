namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    // links are left alone: a person can point one anywhere, and this runs as SYSTEM
    private const string RemoveOldFiles = """
        $script:files = 0
        $script:bytes = 0
        function Remove-OldFile($Folder, $Before) {
            foreach ($item in Get-ChildItem -LiteralPath $Folder -Force -ErrorAction SilentlyContinue) {
                if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
                $old = $item.LastWriteTime -lt $Before -and $item.CreationTime -lt $Before
                try {
                    if ($item.PSIsContainer) {
                        Remove-OldFile $item.FullName $Before
                        if ($old -and -not (Get-ChildItem -LiteralPath $item.FullName -Force | Select-Object -First 1)) { [IO.Directory]::Delete($item.FullName) }
                    } elseif ($old) {
                        $size = $item.Length
                        if ($item.IsReadOnly) { $item.IsReadOnly = $false }
                        [IO.File]::Delete($item.FullName)
                        $script:files++
                        $script:bytes += $size
                    }
                } catch { continue }
            }
        }
        """;

    private static BuiltIn[] DiskScripts =>
    [
        new("clear-temp", "Clear temp files")
        {
            About = "Deletes old files from the places you select. Files that are in use stay.",
            Minutes = 60,
            Options =
            [
                Ticks(
                    "places",
                    "Delete from",
                    ["Windows temp folder", "Users' temp folders", "Recycle Bins", "Windows Update downloads"],
                    "Windows temp folder", "Users' temp folders"),
                new()
                {
                    Key = "days",
                    Kind = ScriptOptions.Number,
                    Label = "Older than",
                    Unit = "days",
                    Value = ["7"],
                    Before = ["0"],
                    Least = 0,
                    Most = 3650,
                },
            ],
            Body = $$"""
                {{RemoveOldFiles}}
                $before = (Get-Date).AddDays(-$days)
                if ($places -contains 'Windows temp folder') { Remove-OldFile "$env:windir\Temp" $before }
                if ($places -contains "Users' temp folders") {
                    foreach ($user in Get-ChildItem "$env:SystemDrive\Users" -Directory -Force -ErrorAction SilentlyContinue) {
                        $path = $user.FullName
                        $linked = $user.Attributes -band [IO.FileAttributes]::ReparsePoint
                        foreach ($part in 'AppData', 'Local', 'Temp') {
                            $path = Join-Path $path $part
                            $at = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
                            if (-not $at -or $at.Attributes -band [IO.FileAttributes]::ReparsePoint) { $linked = $true; break }
                        }
                        if (-not $linked) { Remove-OldFile $path $before }
                    }
                }
                if ($places -contains 'Recycle Bins') {
                    foreach ($disk in Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3') {
                        # $I is written when something is deleted, and $R is what was deleted.
                        $bins = Get-ChildItem -LiteralPath "$($disk.DeviceID)\`$Recycle.Bin" -Directory -Force -ErrorAction SilentlyContinue
                        $bins | Get-ChildItem -Filter '$I*' -File -Force -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -lt $before } | ForEach-Object {
                            $deleted = Get-Item -LiteralPath (Join-Path $_.DirectoryName ('$R' + $_.Name.Substring(2))) -Force -ErrorAction SilentlyContinue
                            try {
                                if ($deleted -and -not ($deleted.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                                    if ($deleted.PSIsContainer) {
                                        Remove-OldFile $deleted.FullName ([DateTime]::MaxValue)
                                        [IO.Directory]::Delete($deleted.FullName)
                                    } else {
                                        $size = $deleted.Length
                                        [IO.File]::Delete($deleted.FullName)
                                        $script:files++
                                        $script:bytes += $size
                                    }
                                }
                                [IO.File]::Delete($_.FullName)
                            } catch { return }
                        }
                    }
                }
                if ($places -contains 'Windows Update downloads') {
                    $running = (Get-Service wuauserv).Status -eq 'Running'
                    Stop-Service wuauserv -Force -ErrorAction SilentlyContinue
                    Remove-OldFile "$env:windir\SoftwareDistribution\Download" $before
                    if ($running) { Start-Service wuauserv -ErrorAction SilentlyContinue }
                }
                'Deleted {0:N0} files, {1:N0} MB.' -f $script:files, ($script:bytes / 1MB)
                """,
        },
        new("old-profiles", "Delete old user profiles")
        {
            About = "Deletes the profiles of people who have not signed in to the computer for a while, with their files. "
                + "Profiles in use and the built-in Administrator stay.",
            Minutes = 60,
            Options = [Days("Not used for", 90)],
            Body = """
                $before = (Get-Date).AddDays(-$days)
                $deleted = 0
                foreach ($p in Get-CimInstance Win32_UserProfile -Filter 'Special=FALSE AND Loaded=FALSE') {
                    if ($p.SID -notmatch '^S-1-(5-21|12-1)-' -or $p.SID -like 'S-1-5-21-*-500') { continue }
                    # The last sign-in. LastUseTime also moves when something only reads the profile, so it is used where Windows kept no sign-in.
                    $key = Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$($p.SID)" -ErrorAction SilentlyContinue
                    $used = $p.LastUseTime
                    if ($key.LocalProfileLoadTimeHigh) {
                        $used = [DateTime]::FromFileTime(([long]$key.LocalProfileLoadTimeHigh -shl 32) -bor ([long]$key.LocalProfileLoadTimeLow -band 0xFFFFFFFFL))
                    }
                    if (-not $used -or $used -ge $before) { continue }
                    try {
                        Remove-CimInstance -InputObject $p -ErrorAction Stop
                        "$($p.LocalPath): deleted, last used $($used.ToString('d'))"
                        $deleted++
                    } catch { "$($p.LocalPath): $($_.Exception.Message)" }
                }
                "Deleted $deleted profile(s)."
                """,
        },
        new("component-cleanup", "Clean up the component store")
        {
            About = "Removes Windows components that updates have replaced (DISM StartComponentCleanup).",
            Minutes = 120,
            Body = """
                $drive = $env:SystemDrive.TrimEnd(':')
                $free = (Get-PSDrive $drive).Free
                & dism.exe /Online /English /Cleanup-Image /StartComponentCleanup | Where-Object { $_ -and $_ -notmatch '%' }
                $code = $LASTEXITCODE
                'Freed {0:N1} GB.' -f [Math]::Max(0, ((Get-PSDrive $drive).Free - $free) / 1GB)
                if ($code -notin 0, 3010) { exit $code }
                """,
        },
        new("disk-space", "Disk space")
        {
            About = "Lists each drive with its size and free space.",
            Body = """
                Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' |
                    Select-Object DeviceID, @{n='SizeGB';e={[math]::Round($_.Size / 1GB)}}, @{n='FreeGB';e={[math]::Round($_.FreeSpace / 1GB)}} |
                    Format-Table -AutoSize
                """,
        },
        new("disk-health", "Disk health")
        {
            About = "Lists each physical disk and its health status.",
            Body = """
                Get-PhysicalDisk | Select-Object FriendlyName, MediaType, HealthStatus, OperationalStatus, @{n='SizeGB';e={[math]::Round($_.Size / 1GB)}} |
                    Format-Table -AutoSize
                """,
        },
    ];
}
