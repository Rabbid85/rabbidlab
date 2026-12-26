namespace RabbidLab.Server;

/// <summary>Built-in scripts: common admin tasks. What each one asks for (ScriptOptions.cs) is set when it is run. They can't be edited or deleted; Duplicate makes an editable copy.</summary>
public static class BuiltInScripts
{
    public const string Prefix = "builtin-";

    public static bool Is(string? id) => id is not null && id.StartsWith(Prefix, StringComparison.Ordinal);

    // What a script is about: how Add scripts groups them. Who may run one goes by its category (DeviceScripts), not by this.
    private const string Services = "Services";
    private const string Printing = "Printing";
    private const string Disk = "Disk and cleanup";
    private const string Updates = "Windows Update";
    private const string Repair = "Repair";
    private const string Net = "Network";
    private const string Security = "Security";
    private const string Users = "Users";
    private const string Domain = "Domain";
    private const string Software = "Software";
    private const string Power = "Power and startup";
    public static readonly IReadOnlyList<string> Topics = [Services, Printing, Disk, Updates, Repair, Net, Security, Users, Domain, Software, Power];

    private static DeviceScript S(string topic, string id, string name, string language, string about, string text, int minutes = DeviceScripts.UsualMinutes, string? says = null, params ScriptOption[] options)
    {
        var script = new DeviceScript
        {
            Id = Prefix + id, Name = name, Language = language, About = about, Text = DeviceScripts.Clean(text), Body = text, Minutes = minutes, BuiltIn = true,
            Topic = topic, Says = says, Options = options, Changed = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc),
        };
        script.Text = ScriptOptions.TextOf(script, null);
        return script;
    }

    private const string Ps = DeviceScripts.PowerShell;
    private const string Cmd = DeviceScripts.Command;

    private static ScriptOption TheServices(params string[] before) => new() { Key = ScriptOptions.Services, Kind = ScriptOptions.Services, Label = "Services", Before = before };

    private static ScriptOption Pick(string key, string label, string[] choices, params int[] minutes) =>
        new() { Key = key, Kind = ScriptOptions.Pick, Label = label, Choices = choices, Value = [choices[0]], Minutes = minutes };

    private static ScriptOption Ticks(string key, string label, string[] choices, params string[] value) => new() { Key = key, Kind = ScriptOptions.Ticks, Label = label, Choices = choices, Value = value };

    private static ScriptOption Number(string key, string label, string unit, int value, int least, int most, int? before = null) =>
        new() { Key = key, Kind = ScriptOptions.Number, Label = label, Unit = unit, Value = [$"{value}"], Least = least, Most = most, Before = before is null ? null : [$"{before}"] };

    private static ScriptOption Typed(string key, string label, string hint, string pattern, string? value = null, string? before = null) =>
        new() { Key = key, Kind = ScriptOptions.Text, Label = label, Hint = hint, Pattern = pattern, Value = value is null ? [] : [value], Before = before is null ? null : [before] };

    private const string DriveLetter = "^[A-Za-z]:$";
    private const string WingetId = "^[A-Za-z0-9][A-Za-z0-9._+-]*$";

    // SYSTEM has no winget on its path: the one Windows came with is under WindowsApps.
    private const string FindWinget = """
        $winget = Get-ChildItem "$env:ProgramFiles\WindowsApps\Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe\winget.exe" -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime | Select-Object -Last 1
        if (-not $winget) { 'winget is not on this computer.'; exit 1 }
        """;

    // The computer's domain for nltest, or a plain stop on a computer that isn't in one.
    private const string FindDomain = """
        $cs = Get-CimInstance Win32_ComputerSystem
        if (-not $cs.PartOfDomain) { "$env:COMPUTERNAME isn't in a domain (workgroup $($cs.Domain))."; exit 1 }
        $domain = $cs.Domain
        """;

    // Whether the computer's trust with the domain works, first as one line, then nltest's own answer.
    private const string SecureChannel = """
        $ok = Test-ComputerSecureChannel -ErrorAction SilentlyContinue
        "Secure channel to ${domain}: $(if ($ok) { 'healthy' } else { 'BROKEN' })"
        & nltest.exe "/sc_query:$domain"
        """;

    // Deletes files older than a time. Links are left alone: a user can point one anywhere, and this runs as SYSTEM.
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

    // What the three debloat scripts look at. What a computer uses is not in it: Search, printing, Xbox, Bluetooth, updates, error reports, and Recall, whose policy deletes its snapshots.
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

    // The parts of each: a service, scheduled tasks and policies, how each is now, and how to change one.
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

    // What can be selected in Windows debloat: the names in its list.
    private static readonly string[] DebloatExtras =
    [
        "Game recording", "Diagnostic data sent to Microsoft", "Windows AI service", "Offline maps", "Windows Media Player sharing", "Store demo mode",
        "Edge running in the background", "Sharing updates with other computers", "Advertising ID",
    ];

    public static readonly IReadOnlyList<DeviceScript> All =
    [
        // --- Services ---
        S(Services, "restart-service", "Restart, start or stop services", Ps, "Restarts, starts or stops the services you select, one after another. Services that depend on them stop first and start again after a restart.", """
            $failed = 0
            foreach ($name in $services) {
                $service = Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $name }
                if (-not $service) { "${name}: not on this computer."; continue }
                # The client runs this script, so stopping it would stop the script.
                if ($service.Name -like 'RabbidLabClient*') { "$($service.DisplayName): left as it is."; continue }
                try {
                    if ($action -eq 'Start') {
                        if ($service.Status -ne 'Running') { Start-Service -InputObject $service -ErrorAction Stop }
                    } elseif ($action -eq 'Stop') {
                        Stop-Service -InputObject $service -Force -ErrorAction Stop
                    } else {
                        $dependents = @($service.DependentServices | Where-Object { $_.Status -eq 'Running' })
                        Restart-Service -InputObject $service -Force -ErrorAction Stop
                        foreach ($d in $dependents) {
                            $d.Refresh()
                            if ($d.Status -ne 'Running') { Start-Service -InputObject $d -ErrorAction Stop }
                        }
                    }
                    $service.Refresh()
                    "$($service.DisplayName) ($name): $($service.Status)"
                } catch {
                    "$($service.DisplayName) ($name): $($_.Exception.Message)"
                    $failed++
                }
            }
            if ($failed) { exit 1 }
            """, says: "{action} {services}", options: [Pick("action", "Action", ["Restart", "Start", "Stop"]), TheServices("Spooler")]),
        S(Services, "service-startup", "Change how services start", Ps, "Sets the startup type of the services you select. A service that is running keeps running.", """
            $how = @{ 'Automatic' = 'auto'; 'Automatic (delayed start)' = 'delayed-auto'; 'Manual' = 'demand'; 'Disabled' = 'disabled' }[$type]
            $failed = 0
            foreach ($name in $services) {
                $service = Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $name }
                if (-not $service) { "${name}: not on this computer."; continue }
                if ($service.Name -like 'RabbidLabClient*') { "$($service.DisplayName): left as it is."; continue }
                $said = & sc.exe config $service.Name start= $how
                if ($LASTEXITCODE -eq 0) { "$($service.DisplayName) ($name): $type" } else { "$($service.DisplayName) ($name): $($said -join ' ')"; $failed++ }
            }
            if ($failed) { exit 1 }
            """, says: "Set {services} to {type}", options: [Pick("type", "Startup type", ["Automatic", "Automatic (delayed start)", "Manual", "Disabled"]), TheServices()]),
        S(Services, "start-stopped-services", "Start services that have stopped", Ps, "Starts every service that is set to Automatic and is not running. Services that Windows starts only when something needs them are left alone.", """
            $stopped = @(Get-CimInstance Win32_Service -Filter "StartMode='Auto' AND State='Stopped'" |
                Where-Object { -not (Test-Path "HKLM:\SYSTEM\CurrentControlSet\Services\$($_.Name)\TriggerInfo") })
            if (-not $stopped) { 'Every automatic service is running.'; exit 0 }
            $failed = 0
            foreach ($s in $stopped) {
                try {
                    Get-Service | Where-Object { $_.Name -eq $s.Name } | Start-Service -ErrorAction Stop
                    "$($s.DisplayName) ($($s.Name)): started"
                } catch {
                    "$($s.DisplayName) ($($s.Name)): $($_.Exception.Message)"
                    $failed++
                }
            }
            if ($failed) { exit 1 }
            """),
        S(Services, "list-services", "List services", Ps, "Lists services with their status and startup type. Read-only.", """
            $all = Get-CimInstance Win32_Service | Sort-Object DisplayName
            if ($list -eq 'Automatic services that are stopped') { $all = $all | Where-Object { $_.StartMode -eq 'Auto' -and $_.State -ne 'Running' } }
            if ($list -eq 'Services that are not from Microsoft') {
                $all = $all | Where-Object {
                    $path = if ($_.PathName -match '^"([^"]+)"') { $Matches[1] } elseif ($_.PathName -match '^(.+?\.exe)') { $Matches[1] }
                    -not $path -or (Get-Item -LiteralPath $path -ErrorAction SilentlyContinue).VersionInfo.CompanyName -notlike 'Microsoft*'
                }
            }
            if (-not $all) { 'None.'; exit 0 }
            $all | Format-Table DisplayName, Name, State, StartMode -AutoSize | Out-String -Width 200
            """, options: Pick("list", "List", ["Every service", "Automatic services that are stopped", "Services that are not from Microsoft"])),
        S(Services, "end-program", "End a program", Ps, "Closes a program for everyone who has it open on the computer. Unsaved work in it is lost.", """
            $name = $program -replace '\.exe$'
            $keep = 'System', 'Idle', 'Registry', 'Memory Compression', 'smss', 'csrss', 'wininit', 'winlogon', 'services', 'lsass', 'lsaiso', 'svchost', 'dwm', 'fontdrvhost', 'RabbidLab-Client'
            if ($keep -contains $name) { "$program is part of Windows or the client, so it was not ended."; exit 1 }
            $open = @(Get-Process | Where-Object { $_.ProcessName -eq $name -and $_.Id -ne $PID })
            if (-not $open) { "$program is not running."; exit 0 }
            $open | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
            $left = @(Get-Process | Where-Object { $_.ProcessName -eq $name -and $open.Id -contains $_.Id -and $_.Id -ne $PID })
            "Ended $($open.Count - $left.Count) of $($open.Count)."
            if ($left) { exit 1 }
            """, says: "End {program}", options: Typed("program", "Program", "Teams.exe", @"^[^\\/:*?""<>|]+$")),
        S(Services, "debloat-check", "Windows debloat: check", Ps,
            "Lists the Windows extras most people never use and whether each is on, then the services other programs start with Windows and the memory they use. Read-only.", $$"""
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
            """),
        S(Services, "debloat", "Windows debloat: turn off extras", Ps,
            "Turns off the Windows extras you select: their services, scheduled tasks and policies. Windows debloat: undo puts them back. Edge then says it is managed by your organization.", $$"""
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
            """, options: Ticks("extras", "Turn off", DebloatExtras, DebloatExtras)),
        S(Services, "debloat-undo", "Windows debloat: undo", Ps,
            "Puts back everything Windows debloat turned off on this computer, the way it was before. What was already off stays off.", $$"""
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
            """),

        // --- Printing ---
        S(Printing, "clear-print-queue", "Clear a stuck print queue", Ps, "Stops the Print Spooler service, deletes the queued print jobs and starts the service again.", """
            Stop-Service -Name Spooler -Force
            $jobs = Get-ChildItem "$env:windir\System32\spool\PRINTERS" -File -ErrorAction SilentlyContinue
            $jobs | Remove-Item -Force -ErrorAction SilentlyContinue
            Start-Service -Name Spooler
            "Cleared $(@($jobs).Count) file(s) from the print queue. The spooler is $((Get-Service Spooler).Status)."
            """),
        S(Printing, "old-print-jobs", "Delete old print jobs", Ps, "Deletes print jobs that have waited too long. Newer ones still print.", """
            $before = (Get-Date).AddHours(-$hours)
            $deleted = 0
            foreach ($printer in Get-Printer) {
                foreach ($job in Get-PrintJob -PrinterName $printer.Name -ErrorAction SilentlyContinue | Where-Object { $_.SubmittedTime -lt $before }) {
                    "$($printer.Name): $($job.DocumentName), from $($job.UserName), $($job.SubmittedTime)"
                    Remove-PrintJob -InputObject $job
                    $deleted++
                }
            }
            "Deleted $deleted print job(s)."
            """, options: Number("hours", "Older than", "hours", 24, 1, 8760)),
        S(Printing, "printers", "List printers", Ps, "Lists each printer with its driver, port and status. Read-only.", """
            Get-Printer | Sort-Object Name | Format-Table Name, DriverName, PortName, PrinterStatus, JobCount -AutoSize | Out-String -Width 200
            """),

        // --- Disk and cleanup ---
        S(Disk, "clear-temp", "Clear temp files", Ps, "Deletes old files from the places you select. Files that are in use stay.", $$"""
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
            """, 60, options:
            [
                Ticks("places", "Delete from", ["Windows temp folder", "Users' temp folders", "Recycle Bins", "Windows Update downloads"], "Windows temp folder", "Users' temp folders"),
                Number("days", "Older than", "days", 7, 0, 3650, before: 0),
            ]),
        S(Disk, "old-profiles", "Delete old user profiles", Ps, "Deletes the profiles of people who have not signed in to the computer for a while, with their files. Profiles in use and the built-in Administrator stay.", """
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
            """, 60, options: Number("days", "Not used for", "days", 90, 1, 3650)),
        S(Disk, "component-cleanup", "Clean up the component store", Ps, "Removes Windows components that updates have replaced (DISM StartComponentCleanup).", """
            $drive = $env:SystemDrive.TrimEnd(':')
            $free = (Get-PSDrive $drive).Free
            & dism.exe /Online /English /Cleanup-Image /StartComponentCleanup | Where-Object { $_ -and $_ -notmatch '%' }
            $code = $LASTEXITCODE
            'Freed {0:N1} GB.' -f [Math]::Max(0, ((Get-PSDrive $drive).Free - $free) / 1GB)
            if ($code -notin 0, 3010) { exit $code }
            """, 120),
        S(Disk, "disk-space", "Disk space", Ps, "Lists each drive with its size and free space.", """
            Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' |
                Select-Object DeviceID, @{n='SizeGB';e={[math]::Round($_.Size / 1GB)}}, @{n='FreeGB';e={[math]::Round($_.FreeSpace / 1GB)}} |
                Format-Table -AutoSize
            """),
        S(Disk, "disk-health", "Disk health", Ps, "Lists each physical disk and its health status.", """
            Get-PhysicalDisk | Select-Object FriendlyName, MediaType, HealthStatus, OperationalStatus, @{n='SizeGB';e={[math]::Round($_.Size / 1GB)}} |
                Format-Table -AutoSize
            """),

        // --- Windows Update ---
        S(Updates, "windows-update-sources", "Windows Update: compare update sources", Ps,
            "Use when the missing update count differs from the Windows Update page. Lists the update settings, each update service and what it offers, with the details that decide what is counted. Read-only.", """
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
            """, 20),
        S(Updates, "reset-windows-update", "Reset Windows Update", Ps, "Stops the update services, sets their cache aside and starts them again. Use when updates keep failing to download or install.", """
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
            """, 15),
        S(Updates, "recent-updates", "Installed updates", Ps, "Lists the Windows updates installed lately. Read-only.", """
            $found = @(Get-HotFix | Where-Object { $_.InstalledOn -gt (Get-Date).AddDays(-$days) } | Sort-Object InstalledOn -Descending)
            if (-not $found) { "No updates were installed in the last $days days."; exit 0 }
            $found | Format-Table HotFixID, Description, InstalledOn -AutoSize
            """, options: Number("days", "In the last", "days", 30, 1, 3650)),
        S(Updates, "uninstall-update", "Uninstall an update", Ps, "Uninstalls one Windows update by its KB number, without restarting. Windows can install it again unless it is declined.", """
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
            """, 60, says: "Uninstall {kb}", options: Typed("kb", "Update", "KB5034441", @"^([Kk][Bb])?\d{6,8}$")),

        // --- Repair ---
        S(Repair, "repair-system-files", "Repair system files", Ps, "Repairs the Windows image with DISM, then runs the System File Checker (sfc /scannow).", """
            '== DISM'
            & dism.exe /Online /English /Cleanup-Image /RestoreHealth | Where-Object { $_ -and $_ -notmatch '%' }
            $code = $LASTEXITCODE
            '== System File Checker'
            # sfc writes UTF-16.
            $usual = [Console]::OutputEncoding
            [Console]::OutputEncoding = [Text.Encoding]::Unicode
            $said = & sfc.exe /scannow
            [Console]::OutputEncoding = $usual
            $said | Where-Object { $_.Trim() -and $_ -notmatch '%' }
            if ($code -notin 0, 3010) { exit $code }
            """, 120),
        S(Repair, "check-disk", "Check a disk for errors", Ps, "Scans a drive for file system errors while it is in use. The job fails if it finds errors and is set to only report them.", """
            if (-not (Test-Path "$drive\")) { "There is no drive $drive on this computer."; exit 1 }
            $found = "$(Repair-Volume -DriveLetter $drive.Substring(0, 1) -Scan -ErrorAction Stop)"
            "${drive}: $found"
            if ($found -eq 'NoErrorsFound') { exit 0 }
            if ($errors -eq 'Only report them') { exit 1 }
            & fsutil.exe dirty set $drive
            if ($LASTEXITCODE) { exit $LASTEXITCODE }
            'Windows checks and repairs the drive at the next restart.'
            """, 120, options: [Typed("drive", "Drive", "C:", DriveLetter, "C:"), Pick("errors", "If it finds errors", ["Only report them", "Repair them at the next restart"])]),
        S(Repair, "repair-wmi", "Repair the WMI repository", Ps, "Checks the WMI repository and rebuilds it if it is damaged (winmgmt /salvagerepository).", """
            & winmgmt.exe /verifyrepository
            & winmgmt.exe /salvagerepository
            if ($LASTEXITCODE) { exit $LASTEXITCODE }
            & winmgmt.exe /verifyrepository
            """, 15),
        S(Repair, "sync-clock", "Sync the clock", Ps, "Sets the clock from the computer's time source: its domain, or the time server set in Windows.", """
            if ((Get-Service W32Time).Status -ne 'Running') { Start-Service W32Time }
            & w32tm.exe /resync /rediscover
            $code = $LASTEXITCODE
            "Time source: $(& w32tm.exe /query /source)"
            "The clock says $(Get-Date)."
            if ($code) { exit $code }
            """),
        S(Repair, "system-errors", "Errors in the System log", Ps, "Lists the newest errors from the System event log, up to 50. Read-only.", """
            $found = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; Level = 1, 2; StartTime = (Get-Date).AddHours(-$hours) } -MaxEvents 50 -ErrorAction SilentlyContinue)
            if (-not $found) { "No errors in the last $hours hours."; exit 0 }
            $found | Format-Table TimeCreated, ProviderName, Id, Message -Wrap
            """, options: Number("hours", "From the last", "hours", 24, 1, 8760)),

        // --- Network ---
        S(Net, "flush-dns", "Flush DNS", Cmd, "Clears the DNS client cache.", "ipconfig /flushdns"),
        S(Net, "renew-ip", "Renew the IP address", Ps, "Asks the DHCP server for the address again on each adapter that uses DHCP. Adapters with a static address are left alone.", """
            $adapters = @(Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=TRUE AND DHCPEnabled=TRUE')
            if (-not $adapters) { 'No network adapter here uses DHCP.'; exit 0 }
            $failed = 0
            foreach ($a in $adapters) {
                $code = (Invoke-CimMethod -InputObject $a -MethodName RenewDHCPLease).ReturnValue
                if ($code -eq 0) { "$($a.Description): $((Get-CimInstance -InputObject $a).IPAddress -join ', ')" } else { "$($a.Description): not renewed (code $code)"; $failed++ }
            }
            if ($failed) { exit 1 }
            """),
        S(Net, "reset-network", "Reset the network stack", Ps, "Resets Winsock, and TCP/IP where no adapter has a static address. It takes effect after a restart.", """
            & netsh.exe winsock reset
            $static = Get-CimInstance Win32_NetworkAdapterConfiguration -Filter 'IPEnabled=TRUE AND DHCPEnabled=FALSE'
            if ($static) { 'TCP/IP was not reset: this computer has a static address, and a reset would remove it.' } else { & netsh.exe int ip reset }
            'Restart the computer to finish.'
            exit 0
            """),
        S(Net, "test-connection", "Test a connection", Ps, "Tests whether the computer can reach an address on a TCP port. The job fails where it cannot. Read-only.", """
            $client = New-Object Net.Sockets.TcpClient
            try {
                $found = [Net.Dns]::GetHostAddresses($address) | ForEach-Object { "$_" }
                "$address is $($found -join ', ')"
                if (-not $client.ConnectAsync($address, $port).Wait(5000)) { throw 'no answer within 5 seconds' }
                "Port ${port}: reachable"
            } catch {
                $why = $_.Exception
                while ($why.InnerException) { $why = $why.InnerException }
                "Port $port on ${address}: $($why.Message)"
                exit 1
            } finally { $client.Dispose() }
            """, says: "Test the connection to {address}", options: [Typed("address", "Address", "fs01", "^[A-Za-z0-9._:-]+$"), Number("port", "Port", "", 445, 1, 65535)]),
        S(Net, "network", "Network settings", Cmd, "Lists each network adapter with its IP addresses, gateway and DNS servers.", "ipconfig /all"),

        // --- Security ---
        S(Security, "defender-scan", "Microsoft Defender scan", Ps, "Updates Microsoft Defender, then scans the computer.", """
            Update-MpSignature
            Start-MpScan -ScanType $(if ($scan -eq 'Full scan') { 'FullScan' } else { 'QuickScan' })
            Get-MpComputerStatus | Format-List AntivirusSignatureLastUpdated, QuickScanEndTime, FullScanEndTime
            $threats = @(Get-MpThreatDetection | Where-Object { $_.InitialDetectionTime -gt (Get-Date).AddDays(-1) })
            "Threats found in the last day: $($threats.Count)"
            """, 60, options: Pick("scan", "Scan", ["Quick scan", "Full scan"], 60, 240)),
        S(Security, "update-defender", "Update Microsoft Defender", Ps, "Gets the newest security intelligence.", """
            Update-MpSignature -ErrorAction Stop
            Get-MpComputerStatus | Format-List AntivirusSignatureVersion, AntivirusSignatureLastUpdated
            """, 15),
        S(Security, "firewall-on", "Turn on Windows Firewall", Ps, "Turns on the firewall for the networks you select.", """
            Set-NetFirewallProfile -Profile $networks -Enabled True -ErrorAction Stop
            Get-NetFirewallProfile | Format-Table Name, Enabled -AutoSize
            """, options: Ticks("networks", "Networks", ["Domain", "Private", "Public"], "Domain", "Private", "Public")),
        S(Security, "local-admins", "Local administrators", Ps, "Lists the members of the local Administrators group.", """
            Get-LocalGroupMember -SID 'S-1-5-32-544' | Format-Table Name, ObjectClass, PrincipalSource -AutoSize
            """),
        S(Security, "bitlocker-status", "BitLocker status", Ps, "Lists each drive and whether it is encrypted. Read-only.", """
            if (-not (Get-Command Get-BitLockerVolume -ErrorAction SilentlyContinue)) { 'BitLocker is not installed on this computer.'; exit 0 }
            Get-BitLockerVolume | Format-Table MountPoint, VolumeStatus, ProtectionStatus, EncryptionPercentage, @{n='Protectors';e={$_.KeyProtector.KeyProtectorType -join ', '}} -AutoSize |
                Out-String -Width 200
            """),
        S(Security, "failed-sign-ins", "Failed sign-ins", Ps, "Lists failed sign-ins with the account and where they came from, newest first, up to 200. Read-only.", """
            try {
                $found = @(Get-WinEvent -FilterHashtable @{ LogName = 'Security'; Id = 4625; StartTime = (Get-Date).AddHours(-$hours) } -MaxEvents 200 -ErrorAction Stop)
            } catch {
                if ($_.FullyQualifiedErrorId -like 'NoMatchingEventsFound*') { "No failed sign-ins in the last $hours hours."; exit 0 }
                "The Security log could not be read: $($_.Exception.Message)"; exit 1
            }
            $found | ForEach-Object {
                $data = @{}
                foreach ($d in ([xml]$_.ToXml()).Event.EventData.Data) { $data[$d.Name] = $d.'#text' }
                [pscustomobject]@{ Time = $_.TimeCreated; Account = "$($data.TargetDomainName)\$($data.TargetUserName)"; From = $data.WorkstationName; Address = $data.IpAddress; Type = $data.LogonType }
            } | Format-Table -AutoSize | Out-String -Width 200
            """, options: Number("hours", "From the last", "hours", 24, 1, 8760)),

        // --- Users ---
        S(Users, "signed-in", "Signed-in users", Cmd, "Lists users signed in locally or over Remote Desktop.", """
            quser 2>nul
            if errorlevel 1 echo Nobody is signed in.
            exit /b 0
            """),
        S(Users, "sign-out-disconnected", "Sign out disconnected users", Ps, "Signs out users who disconnected and have not come back. Unsaved work in their programs is lost.", """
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
            """, options: Number("hours", "Disconnected for", "hours", 8, 1, 8760)),

        // --- Domain ---
        S(Domain, "gpupdate", "Update Group Policy", Cmd, "Applies Group Policy now.", "gpupdate /force /wait:120", 5),
        S(Domain, "secure-channel", "Domain trust (secure channel)", Ps, "Tests the computer's secure channel with the domain, using Test-ComputerSecureChannel and nltest. The job fails if the secure channel is broken.", $$"""
            {{FindDomain}}
            {{SecureChannel}}
            if (-not $ok -and $broken -eq 'Repair it') {
                & nltest.exe "/sc_reset:$domain"
                $ok = Test-ComputerSecureChannel -ErrorAction SilentlyContinue
                "After the repair: $(if ($ok) { 'healthy' } else { 'still broken. Join the computer to the domain again.' })"
            }
            if (-not $ok) { exit 1 }
            """, options: Pick("broken", "If it is broken", ["Only report it", "Repair it"])),
        S(Domain, "find-dc", "Domain controller in use", Ps, "Shows the domain controller and site this computer uses, from nltest /dsgetdc. Read-only.", $$"""
            {{FindDomain}}
            & nltest.exe "/dsgetdc:$domain"
            ''
            & nltest.exe /dsgetsite
            """),
        S(Domain, "dc-list", "List domain controllers", Ps, "Lists each domain controller in the domain with its site and roles, from nltest /dclist. Read-only.", $$"""
            {{FindDomain}}
            & nltest.exe "/dclist:$domain"
            """),
        S(Domain, "domain-trusts", "Domain trusts", Cmd, "Lists the domain's trust relationships, from nltest /domain_trusts /all_trusts. Read-only.", "nltest /domain_trusts /all_trusts"),
        S(Domain, "whoami", "Script run-as account", Cmd, "Shows the account that scripts run as on this computer (SYSTEM), with its groups and privileges, from whoami. Read-only.", @"%SystemRoot%\System32\whoami.exe /user /groups /priv"),
        S(Domain, "domain-report", "Domain report", Ps, "Runs all domain checks: secure channel, domain controller and site, domain controller list, trusts, and the script run-as account. Read-only.", $$"""
            {{FindDomain}}
            "== $env:COMPUTERNAME in $domain"
            ''
            '== Secure channel'
            {{SecureChannel}}
            ''
            '== Domain controller it uses'
            & nltest.exe "/dsgetdc:$domain"
            & nltest.exe /dsgetsite
            ''
            '== Every domain controller'
            & nltest.exe "/dclist:$domain"
            ''
            '== Trusts'
            & nltest.exe /domain_trusts /all_trusts
            ''
            '== Account scripts run as'
            & "$env:SystemRoot\System32\whoami.exe" /user /groups /priv
            if (-not $ok) { exit 1 }
            """, 10),

        // --- Software ---
        S(Software, "winget-install", "Install an app with winget", Ps, "Installs an app for all users by its winget ID.", $"""
            {FindWinget}
            & $winget.FullName install --id $app --exact --silent --scope machine --accept-package-agreements --accept-source-agreements
            exit $LASTEXITCODE
            """, 30, says: "Install {app}", options: Typed("app", "winget ID", "Google.Chrome", WingetId, before: "Google.Chrome")),
        S(Software, "winget-uninstall", "Uninstall an app with winget", Ps, "Uninstalls an app by its winget ID.", $"""
            {FindWinget}
            & $winget.FullName uninstall --id $app --exact --silent --accept-source-agreements
            exit $LASTEXITCODE
            """, 30, says: "Uninstall {app}", options: Typed("app", "winget ID", "Google.Chrome", WingetId, before: "Valve.Steam")),
        S(Software, "winget-update", "Update apps with winget", Ps, "Updates every app installed for all users that winget has a newer version of.", $"""
            {FindWinget}
            & $winget.FullName upgrade --all --silent --scope machine --disable-interactivity --accept-package-agreements --accept-source-agreements
            exit $LASTEXITCODE
            """, 120),
        S(Software, "installed-software", "Installed software", Ps, "Lists the software installed for all users, with versions. Read-only.", """
            Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
                Where-Object { $_.DisplayName -and -not $_.SystemComponent } | Sort-Object DisplayName -Unique |
                Format-Table DisplayName, DisplayVersion, Publisher -AutoSize | Out-String -Width 200
            """),

        // --- Power and startup ---
        S(Power, "uptime", "Uptime and last restart", Ps, "Shows when Windows last started and whether a restart is pending.", """
            $os = Get-CimInstance Win32_OperatingSystem
            $up = (Get-Date) - $os.LastBootUpTime
            "Last restart: $($os.LastBootUpTime)"
            "Up for: $($up.Days) days, $($up.Hours) hours"
            $waiting = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired',
                'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending' | Where-Object { Test-Path $_ }
            if ($waiting) { 'Windows is waiting for a restart.' } else { 'No restart waiting.' }
            """),
        S(Power, "power-plan", "Set the power plan", Ps, "Sets the active power plan. The job fails on a computer that does not have the plan.", """
            $id = @{ 'Balanced' = 'SCHEME_BALANCED'; 'High performance' = 'SCHEME_MIN'; 'Power saver' = 'SCHEME_MAX' }[$plan]
            & powercfg.exe /setactive $id
            if ($LASTEXITCODE) { exit $LASTEXITCODE }
            & powercfg.exe /getactivescheme
            """, says: "Set the power plan to {plan}", options: Pick("plan", "Power plan", ["Balanced", "High performance", "Power saver"])),
        S(Power, "wake-on-lan", "Enable Wake-on-LAN", Ps, "Allows the wired network adapter to wake the computer from sleep and shutdown, and disables Fast startup, which prevents many adapters from waking a shut-down computer. Wake-on-LAN must also be enabled in the BIOS.", """
            $cards = Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.NdisPhysicalMedium -eq 14 }
            if (-not $cards) { 'No wired network card found.'; exit 1 }
            foreach ($c in $cards) {
                "$($c.Name) ($($c.InterfaceDescription)):"
                # The card's own switches, which each maker names its own way: wake on a magic packet, from sleep and from
                # shut down (Realtek: Shutdown Wake-On-Lan; Intel: ...from power off state; PME on some others).
                Get-NetAdapterAdvancedProperty -Name $c.Name -ErrorAction SilentlyContinue |
                    Where-Object { $_.DisplayName -match 'wake on magic packet|shutdown wake|wake from (power off|shutdown)|power off state|enable pme' -and $_.DisplayName -notmatch 'speed' } |
                    ForEach-Object {
                        $on = $_.ValidDisplayValues | Where-Object { $_ -match '^(Enabled|On)$' } | Select-Object -First 1
                        if (-not $on) { return }
                        if ($_.DisplayValue -eq $on) { "  $($_.DisplayName): already on"; return }
                        Set-NetAdapterAdvancedProperty -Name $c.Name -DisplayName $_.DisplayName -DisplayValue $on -NoRestart -ErrorAction SilentlyContinue
                        "  $($_.DisplayName): turned on"
                    }
                # Then Windows' Allow this device to wake the computer.
                Set-NetAdapterPowerManagement -Name $c.Name -WakeOnMagicPacket Enabled -NoRestart -ErrorAction SilentlyContinue
                & powercfg.exe /deviceenablewake "$($c.InterfaceDescription)" | Out-Null
                '  Allowed to wake the computer.'
            }
            Set-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -Value 0 -Type DWord
            'Fast startup is off.'
            'The BIOS has to allow it too: waking from the network on (often Power On By PCI-E, or Wake on LAN), and ErP or deep sleep off.'
            """),
        S(Power, "startup-programs", "Startup programs", Ps, "Lists the programs that start with Windows. Read-only.", """
            Get-CimInstance Win32_StartupCommand | Sort-Object User, Name | Format-Table Name, User, Command -AutoSize | Out-String -Width 250
            """),
    ];

    public static DeviceScript? Find(string? id) => Is(id) ? All.FirstOrDefault(s => s.Id == id) : null;
}
