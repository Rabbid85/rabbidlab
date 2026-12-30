namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    // left out because computers use it: Search, printing, Xbox, Bluetooth, updates, error reports,
    // and Recall, whose policy deletes its snapshots
    private const string Debloat = """
        $list = @(
            @{ What = 'Game recording'; Service = 'BcastDVRUserService'; Policies = 'Windows\GameDVR|AllowGameDVR=0' } # without the policy, Game Bar keeps asking for the service
            @{ What = 'Diagnostic data sent to Microsoft'; Service = 'DiagTrack'; Tasks = 'Customer Experience Improvement Program\Consolidator', 'Customer Experience Improvement Program\UsbCeip',
                'Application Experience\Microsoft Compatibility Appraiser', 'Application Experience\Microsoft Compatibility Appraiser Exp', 'Application Experience\ProgramDataUpdater', 'Autochk\Proxy' }
            @{ What = 'Windows AI service'; Service = 'WSAIFabricSvc'; To = 3 } # manual: an app that needs it can still start it
            @{ What = 'Offline maps'; Service = 'MapsBroker' }
            @{ What = 'Windows Media Player sharing'; Service = 'WMPNetworkSvc' }
            @{ What = 'Store demo mode'; Service = 'RetailDemo' }
            @{ What = 'Edge running in the background'; Policies = 'Edge|StartupBoostEnabled=0', 'Edge|BackgroundModeEnabled=0' }
            @{ What = 'Sharing updates with other computers'; Policies = 'Windows\DeliveryOptimization|DODownloadMode=0' }
            @{ What = 'Advertising ID'; Policies = 'Windows\AdvertisingInfo|DisabledByGroupPolicy=1' }
        )
        """;

    // the parts of each one (a service, tasks and policies), how each is now, and how to change it
    private const string DebloatParts = """
        $services = 'HKLM:\SYSTEM\CurrentControlSet\Services'
        $policies = 'HKLM:\SOFTWARE\Policies\Microsoft'
        $before = 'HKLM:\SOFTWARE\Rabbid Lab\Windows debloat' # how each part was before it was turned off
        function Get-Part($item) {
            if ($item.Service) {
                $at = Get-ItemProperty "$services\$($item.Service)" -ErrorAction SilentlyContinue
                if (-not $at) { return }
                $to = if ($item.To) { $item.To } else { 4 }
                [pscustomobject]@{ Kind = 'service'; Name = $item.Service; Now = $at.Start; To = $to; On = $at.Start -lt $to }
            }
            foreach ($name in $item.Tasks) {
                $task = Get-ScheduledTask -TaskPath "\Microsoft\Windows\$(Split-Path $name)\" -TaskName (Split-Path $name -Leaf) -ErrorAction SilentlyContinue
                if ($task) { [pscustomobject]@{ Kind = 'task'; Name = $name; Now = 1; To = 0; On = "$($task.State)" -ne 'Disabled' } }
            }
            foreach ($policy in $item.Policies) {
                $key, $value, $to = $policy -split '[|=]'
                $now = "$((Get-ItemProperty "$policies\$key" -ErrorAction SilentlyContinue).$value)"
                [pscustomobject]@{ Kind = 'policy'; Name = "$key|$value"; Now = $now; To = $to; On = $now -ne $to }
            }
        }
        function Set-Part($kind, $name, $value) {
            if ($kind -eq 'task') {
                $task = @{ TaskPath = "\Microsoft\Windows\$(Split-Path $name)\"; TaskName = Split-Path $name -Leaf; ErrorAction = 'Stop' }
                if ([int]$value) { Enable-ScheduledTask @task | Out-Null } else { Disable-ScheduledTask @task | Out-Null }
            }
            elseif ($kind -eq 'policy') {
                $key, $item = $name -split '\|'
                if ("$value" -eq '') { Remove-ItemProperty "$policies\$key" -Name $item -ErrorAction SilentlyContinue; return }
                if (-not (Test-Path "$policies\$key")) { New-Item "$policies\$key" -Force -ErrorAction Stop | Out-Null }
                Set-ItemProperty "$policies\$key" -Name $item -Value ([int]$value) -Type DWord -ErrorAction Stop
            }
            # A service with a copy for each user (type 0x40) can only be changed in the registry, the copies too.
            elseif ((Get-ItemProperty "$services\$name").Type -band 0x40) {
                Get-Item "$services\$name", "$services\${name}_*" -ErrorAction SilentlyContinue | ForEach-Object { Set-ItemProperty $_.PSPath -Name Start -Value ([int]$value) -Type DWord -ErrorAction Stop }
            }
            else { Set-Service -Name $name -StartupType $(switch ([int]$value) { 2 { 'Automatic' } 3 { 'Manual' } 4 { 'Disabled' } }) -ErrorAction Stop }
        }
        function Get-Running($name) { @(Get-Service -Name $name, "${name}_*" -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Stopped' }) }
        # Why something has to stay on here, or nothing.
        function Get-Need($item) {
            if ($item.Service -ne 'DiagTrack') { return }
            if ((Get-Service -Name Sense -ErrorAction SilentlyContinue).Status -eq 'Running') { return 'Defender for Endpoint uses it' }
            $enrolled = Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Enrollments' -ErrorAction SilentlyContinue | Where-Object { $_.GetValue('ProviderID') -eq 'MS DM Server' }
            if ($enrolled) { return 'Intune reports use it' }
        }
        """;

    // the same names as in the list above
    private static string[] DebloatExtras =>
    [
        "Game recording",
        "Diagnostic data sent to Microsoft",
        "Windows AI service",
        "Offline maps",
        "Windows Media Player sharing",
        "Store demo mode",
        "Edge running in the background",
        "Sharing updates with other computers",
        "Advertising ID",
    ];

    private static BuiltIn[] DebloatScripts =>
    [
        new("debloat-check", "Windows debloat: check")
        {
            About = "Lists the Windows extras most people never use and whether each is on, then the services other programs "
                + "start with Windows and the memory they use. Read-only.",
            Body = $$"""
                {{Debloat}}
                {{DebloatParts}}
                $list | ForEach-Object {
                    $parts = @(Get-Part $_)
                    $on = @($parts | Where-Object { $_.On })
                    $running = if ($_.Service) { @(Get-Running $_.Service).Count -gt 0 }
                    $state = if (-not $parts) { 'Not on this computer' } elseif (-not $on) { 'Off' } elseif ($on.Count -lt $parts.Count) { 'Partly on' } else { 'On' }
                    if ($running) { $state += ', running now' }
                    $need = Get-Need $_
                    [pscustomobject]@{ Extra = $_.What; State = $state; Keep = $(if ($need) { "$need" }) }
                } | Format-Table -AutoSize
                'Services other programs start with Windows:'
                $memory = @{}
                Get-Process | ForEach-Object { $memory[$_.Id] = $_.WorkingSet64 }
                Get-CimInstance Win32_Service -Filter "StartMode = 'Auto'" |
                    Where-Object { $_.PathName -and $_.PathName -notmatch '\\Windows\\System32\\(svchost|lsass|spoolsv|SearchIndexer|sppsvc)|\\Windows Defender\\' } |
                    Select-Object Name, DisplayName, State, @{n='MB';e={ if ($_.ProcessId) { [math]::Round($memory[[int]$_.ProcessId] / 1MB) } else { 0 } } } |
                    Sort-Object MB -Descending |
                    ForEach-Object { "{0,6}  {1}{2}" -f $(if ($_.State -eq 'Running') { "$($_.MB) MB" } else { 'idle' }), $_.DisplayName, $(if ($_.DisplayName -notlike "*$($_.Name)*") { " ($($_.Name))" }) }
                """,
        },
        new("debloat", "Windows debloat: turn off extras")
        {
            About = "Turns off the Windows extras you select: their services, scheduled tasks and policies. Windows debloat: "
                + "undo puts them back. Edge then says it is managed by your organization.",
            Options = [Ticks("extras", "Turn off", DebloatExtras, DebloatExtras)],
            Body = $$"""
                {{Debloat}}
                {{DebloatParts}}
                $failed = 0
                foreach ($item in $list | Where-Object { $extras -contains $_.What }) {
                    $parts = @(Get-Part $item)
                    if (-not $parts) { "$($item.What): not on this computer."; continue }
                    $on = @($parts | Where-Object { $_.On })
                    if (-not $on) { "$($item.What): already off."; continue }
                    $need = Get-Need $item
                    if ($need) { "$($item.What): left on. $need."; continue }
                    $problem = $null
                    foreach ($part in $on) {
                        try {
                            if (-not (Test-Path $before)) { New-Item $before -Force -ErrorAction Stop | Out-Null }
                            Set-ItemProperty $before -Name "$($part.Kind) $($part.Name)" -Value "$($part.Now)" -Type String -ErrorAction Stop
                            Set-Part $part.Kind $part.Name $part.To
                        }
                        catch { $problem = $_.Exception.Message.Trim() }
                    }
                    if ($problem) { "$($item.What): could not be turned off completely. $problem"; $failed++; continue }
                    $late = $false
                    if ($item.Service) {
                        foreach ($r in Get-Running $item.Service) {
                            try { Stop-Service -InputObject $r -NoWait -ErrorAction Stop; $r.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(15)) } catch { $late = $true }
                        }
                    }
                    "$($item.What): turned off$(if ($late) { ', and stops when the computer restarts' })."
                }
                if ($failed) { exit 1 }
                """,
        },
        new("debloat-undo", "Windows debloat: undo")
        {
            About = "Puts back everything Windows debloat turned off on this computer, the way it was before. What was "
                + "already off stays off.",
            Body = $$"""
                {{DebloatParts}}
                if (-not (Test-Path $before)) { 'Nothing to undo: Windows debloat has not turned anything off on this computer.'; exit 0 }
                $failed = 0
                $was = Get-Item $before
                foreach ($saved in $was.GetValueNames()) {
                    $kind, $name = $saved -split ' ', 2
                    $value = $was.GetValue($saved)
                    try {
                        Set-Part $kind $name $value
                        Remove-ItemProperty $before -Name $saved -ErrorAction Stop
                        if ($kind -eq 'service' -and $value -eq '2') { Start-Service -Name $name -ErrorAction SilentlyContinue }
                        "Back as it was: $kind $name"
                    }
                    catch { "Could not put back $kind ${name}: $($_.Exception.Message.Trim())"; $failed++ }
                }
                if ($failed) { exit 1 }
                Remove-Item $before -Force
                """,
        },
    ];
}
