namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] ServiceScripts =>
    [
        new("restart-service", "Restart, start or stop services")
        {
            About = "Restarts, starts or stops the services you select, one after another. Services that depend on them stop "
                + "first and start again after a restart.",
            Says = "{action} {services}",
            Options =
            [
                Pick("action", "Action", ["Restart", "Start", "Stop"]),
                TheServices("Spooler"),
            ],
            Body = """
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
                """,
        },
        new("service-startup", "Change how services start")
        {
            About = "Sets the startup type of the services you select. A service that is running keeps running.",
            Says = "Set {services} to {type}",
            Options =
            [
                Pick("type", "Startup type", ["Automatic", "Automatic (delayed start)", "Manual", "Disabled"]),
                TheServices(),
            ],
            Body = """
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
                """,
        },
        new("start-stopped-services", "Start services that have stopped")
        {
            About = "Starts every service that is set to Automatic and is not running. Services that Windows starts only "
                + "when something needs them are left alone.",
            Body = """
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
                """,
        },
        new("list-services", "List services")
        {
            About = "Lists services with their status and startup type. Read-only.",
            Options =
            [
                Pick("list", "List", ["Every service", "Automatic services that are stopped", "Services that are not from Microsoft"]),
            ],
            Body = """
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
                """,
        },
        new("end-program", "End a program")
        {
            About = "Closes a program for everyone who has it open on the computer. Unsaved work in it is lost.",
            Says = "End {program}",
            Options = [Typed("program", "Program", "Teams.exe", @"^[^\\/:*?""<>|]+$")],
            Body = """
                $name = $program -replace '\.exe$'
                $keep = 'System', 'Idle', 'Registry', 'Memory Compression', 'smss', 'csrss', 'wininit', 'winlogon', 'services', 'lsass', 'lsaiso', 'svchost', 'dwm', 'fontdrvhost', 'RabbidLab-Client', 'RabbidLab-Client-Guard'
                if ($keep -contains $name) { "$program is part of Windows or the client, so it was not ended."; exit 1 }
                $open = @(Get-Process | Where-Object { $_.ProcessName -eq $name -and $_.Id -ne $PID })
                if (-not $open) { "$program is not running."; exit 0 }
                $open | Stop-Process -Force -ErrorAction SilentlyContinue
                Start-Sleep -Seconds 2
                $left = @(Get-Process | Where-Object { $_.ProcessName -eq $name -and $open.Id -contains $_.Id -and $_.Id -ne $PID })
                "Ended $($open.Count - $left.Count) of $($open.Count)."
                if ($left) { exit 1 }
                """,
        },
    ];
}
