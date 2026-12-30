namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] UpdateScripts =>
    [
        new("windows-update-sources", "Windows Update: compare update sources")
        {
            About = "Use when the missing update count differs from the Windows Update page. Lists the update settings, each "
                + "update service and what it offers, with the details that decide what is counted. Read-only.",
            Minutes = 20,
            Body = """
                $ErrorActionPreference = 'Continue'
                "== $((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version), as $([Security.Principal.WindowsIdentity]::GetCurrent().Name)"
                '== Settings'
                foreach ($key in 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate', 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU',
                    'HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings', 'HKLM:\SOFTWARE\Microsoft\PolicyManager\current\device\Update') {
                    $at = Get-ItemProperty -Path $key -ErrorAction SilentlyContinue
                    if (-not $at) { "  $key : not there"; continue }
                    "  $key"
                    $at.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } | ForEach-Object { "    $($_.Name) = $($_.Value)" }
                }
                '== Services'
                $services = @((New-Object -ComObject Microsoft.Update.ServiceManager).Services)
                foreach ($s in $services) { "  $($s.ServiceID) $($s.Name): default=$($s.IsDefaultAUService) managed=$($s.IsManaged) withAU=$($s.IsRegisteredWithAU) windows=$($s.OffersWindowsUpdates)" }
                $session = New-Object -ComObject Microsoft.Update.Session
                $session.ClientApplicationID = 'Rabbid Lab'
                function Show($name, $id, $selection, $online) {
                    "== $name"
                    try {
                        $searcher = $session.CreateUpdateSearcher()
                        if ($id) { $searcher.ServerSelection = 3; $searcher.ServiceID = $id } elseif ($selection) { $searcher.ServerSelection = $selection }
                        $searcher.Online = $online
                        $found = $searcher.Search('IsInstalled=0 and IsHidden=0').Updates
                        "  $($found.Count) update(s)"
                        foreach ($u in $found) {
                            $kinds = ($u.Categories | ForEach-Object { $_.Name }) -join '; '
                            "  - $($u.Title)"
                            "      type=$($u.Type) autoSelect=$($u.AutoSelectOnWebSites) browseOnly=$($u.BrowseOnly) mandatory=$($u.IsMandatory) autoSelection=$($u.AutoSelection) autoDownload=$($u.AutoDownload) downloaded=$($u.IsDownloaded) action=$($u.DeploymentAction) id=$($u.Identity.UpdateID)"
                            "      $kinds"
                        }
                    } catch {
                        $e = $_.Exception
                        while ($e.InnerException) { $e = $e.InnerException }
                        "  didn't answer: 0x$('{0:X8}' -f $e.HResult) $($e.Message.Trim())"
                    }
                }
                Show 'The usual service, asked online' $null 0 $true
                Show 'The usual service, from what Windows already has (no network)' $null 0 $false
                foreach ($s in $services) { Show "$($s.Name), by its id" $s.ServiceID 0 $true }
                $mu = '7971f918-a847-4430-9279-4a52d1efe18d'
                if (-not ($services | Where-Object { $_.ServiceID -eq $mu })) { Show 'Microsoft Update, by its id (not registered here)' $mu 0 $true }
                Show 'Windows Update itself, past any WSUS server' $null 2 $true
                "== Windows' own scan (Windows Server)"
                try {
                    $scan = Invoke-CimMethod -Namespace root/Microsoft/Windows/WindowsUpdate -ClassName MSFT_WUOperations -MethodName ScanForUpdates -Arguments @{ SearchCriteria = 'IsInstalled=0' } -ErrorAction Stop
                    "  $(@($scan.Updates).Count) update(s)"
                    foreach ($u in $scan.Updates) { "  - $($u.Title)   KB$($u.KBArticleID) id=$($u.UpdateID) severity=$($u.MsrcSeverity)" }
                } catch { "  didn't answer: $($_.Exception.Message.Trim())" }
                """,
        },
        new("reset-windows-update", "Reset Windows Update")
        {
            About = "Stops the update services, sets their cache aside and starts them again. Use when updates keep failing "
                + "to download or install.",
            Minutes = 15,
            Body = """
                $services = 'wuauserv', 'bits', 'cryptsvc'
                $failed = $false
                Stop-Service -Name $services -Force -ErrorAction SilentlyContinue
                foreach ($folder in "$env:windir\SoftwareDistribution", "$env:windir\System32\catroot2") {
                    if (-not (Test-Path $folder)) { continue }
                    try {
                        if (Test-Path "$folder.old") { Remove-Item "$folder.old" -Recurse -Force -ErrorAction Stop }
                        Rename-Item $folder "$(Split-Path $folder -Leaf).old" -ErrorAction Stop
                        "$folder was renamed to $(Split-Path $folder -Leaf).old. Windows makes a new one."
                    } catch {
                        "${folder}: $($_.Exception.Message)"
                        $failed = $true
                    }
                }
                foreach ($name in $services) { Start-Service -Name $name -ErrorAction SilentlyContinue; "${name}: $((Get-Service $name).Status)" }
                if ($failed) { exit 1 }
                """,
        },
        new("recent-updates", "Installed updates")
        {
            About = "Lists the Windows updates installed lately. Read-only.",
            Options = [Days("In the last", 30)],
            Body = """
                $found = @(Get-HotFix | Where-Object { $_.InstalledOn -gt (Get-Date).AddDays(-$days) } | Sort-Object InstalledOn -Descending)
                if (-not $found) { "No updates were installed in the last $(if ($days -eq 1) { "day" } else { "$days days" })."; exit 0 }
                $found | Format-Table HotFixID, Description, InstalledOn -AutoSize
                """,
        },
        new("uninstall-update", "Uninstall an update")
        {
            About = "Uninstalls one Windows update by its KB number, without restarting. Windows can install it again unless "
                + "it is declined.",
            Says = "Uninstall {kb}",
            Minutes = 60,
            Options = [Typed("kb", "Update", "KB5034441", @"^([Kk][Bb])?\d{6,8}$")],
            Body = """
                $number = $kb -replace '\D'
                if (-not $number) { 'Enter the KB number of the update.'; exit 1 }
                # A cumulative update's package is not named after its KB number: its support link is.
                $package = Get-WindowsPackage -Online | Where-Object { $_.PackageState -eq 'Installed' } | Where-Object {
                    $_.PackageName -match "KB$number(\D|$)" -or
                    ($_.PackageName -like 'Package_for_*' -and (Get-WindowsPackage -Online -PackageName $_.PackageName).SupportInformation -match "\D$number(\D|$)")
                } | Select-Object -First 1
                if (-not $package) { "KB$number is not installed."; exit 0 }
                $done = Remove-WindowsPackage -Online -PackageName $package.PackageName -NoRestart -ErrorAction Stop
                "KB$number was uninstalled. $(if ($done.RestartNeeded) { 'Restart the computer to finish.' })"
                """,
        },
    ];
}
