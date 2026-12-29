namespace RabbidLab.Server;

/// <summary>the two Windows Update scripts</summary>
public static class UpdateScripts
{
    // asks every update service there is, one on its own misses half of them
    private const string FindUpdates = """
        $ErrorActionPreference = 'Stop'
        $session = New-Object -ComObject Microsoft.Update.Session
        $session.ClientApplicationID = 'Rabbid Lab'
        $services = @((New-Object -ComObject Microsoft.Update.ServiceManager).Services)
        $seen = @{}
        $all = New-Object System.Collections.ArrayList
        $said = New-Object System.Collections.ArrayList
        $script:answered = 0
        # One source asked: each update counts once, however many sources offer it.
        function Ask($name, $id) {
            try {
                $searcher = $session.CreateUpdateSearcher()
                if ($id) { $searcher.ServerSelection = 3; $searcher.ServiceID = $id }
                $found = $searcher.Search('IsInstalled=0 and IsHidden=0').Updates
                foreach ($u in $found) {
                    $key = $u.Identity.UpdateID
                    if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; [void]$all.Add($u) }
                }
                [void]$said.Add("$name $($found.Count)")
                $script:answered++
            } catch {
                $e = $_.Exception
                while ($e.InnerException) { $e = $e.InnerException }
                [void]$said.Add("$name didn't answer (0x$('{0:X8}' -f $e.HResult))")
            }
        }
        Ask 'the usual service' $null
        foreach ($s in $services) { Ask $s.Name $s.ServiceID }
        $mu = '7971f918-a847-4430-9279-4a52d1efe18d'
        if (-not ($services | Where-Object { $_.ServiceID -eq $mu })) { Ask 'Microsoft Update' $mu }
        # Windows Server's own scan, where the computer has it. What it lists that the others didn't is kept apart: it
        # comes without the details the others give.
        $own = @()
        try {
            $scan = Invoke-CimMethod -Namespace root/Microsoft/Windows/WindowsUpdate -ClassName MSFT_WUOperations -MethodName ScanForUpdates -Arguments @{ SearchCriteria = 'IsInstalled=0' } -ErrorAction Stop
            $own = @($scan.Updates | Where-Object { $_.Title })
            [void]$said.Add("Windows' own scan $($own.Count)")
            $script:answered++
        } catch {
            if ($_.Exception.Message -notmatch 'Invalid namespace|Invalid class') { [void]$said.Add("Windows' own scan didn't answer") }
        }
        if ($script:answered -eq 0) { throw "Windows Update didn't answer: $($said -join ', ')" }
        # Missing is what Windows would put in for you. Antivirus definitions come several times a day, a new version of
        # Windows is its own decision, and Windows marks the ones under Optional updates itself (DeploymentAction 4;
        # the ones it puts in are 1): apart, not counted.
        function Kind($u) {
            $cats = @($u.Categories | ForEach-Object { $_.CategoryID })
            if ($cats -contains 'e0789628-ce08-4437-be74-2495b842f43b') { return 'antivirus definitions' }
            if ($cats -contains '3689bdc8-b205-4af4-8d4a-a63924c5e9d5') { return 'a new version of Windows' }
            if ($u.DeploymentAction -eq 4) { if ($u.Type -eq 2) { return 'optional driver' } else { return 'optional update' } }
            return ''
        }
        $missing = @($all | Where-Object { (Kind $_) -eq '' })
        $apart = @($all | Where-Object { (Kind $_) -ne '' })
        $titles = @{}
        foreach ($u in $all) { $titles[$u.Title] = $true }
        $only = @($own | Where-Object { -not $seen.ContainsKey([string]$_.UpdateID) -and -not $titles.ContainsKey($_.Title) })
        $more = @($only | Where-Object { $_.Title -notmatch 'Security Intelligence Update|Definition Update' })
        $moreApart = @($only | Where-Object { $_.Title -match 'Security Intelligence Update|Definition Update' })

        """;

    /// <summary>only looks, the client sends its new count after any job</summary>
    public static JobStep Check() => DeviceActions.PowerShellStep("Check for updates", 15, FindUpdates + """
        $count = $missing.Count + $more.Count
        if ($count -eq 0) { 'Nothing is missing.' } else { "$count update(s) missing:"; foreach ($u in @($missing) + @($more)) { "  $($u.Title)" } }
        if ($apart.Count + $moreApart.Count) {
            'Also offered, and not counted:'
            foreach ($u in $apart) { "  $($u.Title) ($(Kind $u))" }
            foreach ($u in $moreApart) { "  $($u.Title) (antivirus definitions)" }
        }
        # What went in over the last two days and who put it in. Windows' own page keeps listing an update something
        # else installed until it looks again, so this says why it can show more than is missing.
        try {
            $past = $session.CreateUpdateSearcher()
            $total = $past.GetTotalHistoryCount()
            if ($total) {
                $since = (Get-Date).ToUniversalTime().AddDays(-2)
                $defs = 0
                $recent = @($past.QueryHistory(0, [Math]::Min($total, 80)) | Where-Object { $_.Operation -eq 1 -and $_.ResultCode -eq 2 -and $_.Date -ge $since } |
                    Where-Object { $_.Title -notmatch 'Security Intelligence Update|Definition Update' -or ($defs++) -eq 0 } | Select-Object -First 12)
                if ($recent.Count) {
                    'Installed in the last two days:'
                    foreach ($h in $recent) { "  $($h.Title) ($($h.Date.ToLocalTime().ToString('MMM d, HH:mm')), by $($h.ClientApplicationID))" }
                }
            }
        } catch { }
        "Asked: $($said -join ', ')."
        """);

    /// <summary>no optional drivers, no new version of Windows, and no restart</summary>
    public static JobStep Install() => DeviceActions.PowerShellStep("Install Windows updates", 180, FindUpdates + """
        $found = @($missing) + @($apart | Where-Object { (Kind $_) -eq 'antivirus definitions' })
        $wanted = New-Object -ComObject Microsoft.Update.UpdateColl
        foreach ($u in $found) {
            if ($u.InstallationBehavior.CanRequestUserInput) { "Skipped, it asks questions: $($u.Title)"; continue }
            if (-not $u.EulaAccepted) { $u.AcceptEula() }
            [void]$wanted.Add($u)
        }
        # What only Windows' own scan lists goes in through that scan's own installer, after the rest.
        $rest = @($more) + @($moreApart)
        if ($wanted.Count -eq 0 -and $rest.Count -eq 0) { 'Nothing is missing.'; exit 0 }
        $failed = 0
        $restart = $false
        if ($wanted.Count) {
            "Downloading $($wanted.Count) update(s)."
            $down = $session.CreateUpdateDownloader()
            $down.Updates = $wanted
            [void]$down.Download()
            $ready = New-Object -ComObject Microsoft.Update.UpdateColl
            foreach ($u in $wanted) { if ($u.IsDownloaded) { [void]$ready.Add($u) } else { $failed++; "Not downloaded: $($u.Title)" } }
            if ($ready.Count) {
                "Installing $($ready.Count) update(s)."
                $installer = $session.CreateUpdateInstaller()
                $installer.Updates = $ready
                $result = $installer.Install()
                for ($i = 0; $i -lt $ready.Count; $i++) {
                    $one = $result.GetUpdateResult($i)
                    if ($one.ResultCode -eq 2 -or $one.ResultCode -eq 3) { "Installed: $($ready.Item($i).Title)" }
                    else { $failed++; "Failed (0x$('{0:X8}' -f $one.HResult)): $($ready.Item($i).Title)" }
                }
                if ($result.RebootRequired) { $restart = $true }
            }
        }
        if ($rest.Count) {
            "Installing $($rest.Count) more through Windows' own scan."
            try {
                $done = Invoke-CimMethod -Namespace root/Microsoft/Windows/WindowsUpdate -ClassName MSFT_WUOperations -MethodName InstallUpdates -Arguments @{ Updates = [ciminstance[]]$rest } -ErrorAction Stop
                foreach ($u in $rest) { "Installed: $($u.Title)" }
                if ($done.RebootRequired) { $restart = $true }
            } catch {
                $failed += $rest.Count
                "Failed: $($_.Exception.Message)"
                foreach ($u in $rest) { "  $($u.Title)" }
            }
        }
        if ($restart) { 'Windows needs a restart to finish.' }
        "Asked: $($said -join ', ')."
        if ($failed) { exit 1 }
        """);
}
