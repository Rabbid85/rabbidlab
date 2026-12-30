namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] PowerScripts =>
    [
        new("uptime", "Uptime and last restart")
        {
            About = "Shows when Windows last started and whether a restart is pending.",
            Body = """
                $os = Get-CimInstance Win32_OperatingSystem
                $up = (Get-Date) - $os.LastBootUpTime
                "Last restart: $($os.LastBootUpTime)"
                "Up for: $($up.Days) days, $($up.Hours) hours"
                $waiting = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired',
                    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending' | Where-Object { Test-Path $_ }
                if ($waiting) { 'Windows is waiting for a restart.' } else { 'No restart waiting.' }
                """,
        },
        new("power-plan", "Set the power plan")
        {
            About = "Sets the active power plan. The job fails on a computer that does not have the plan.",
            Says = "Set the power plan to {plan}",
            Options = [Pick("plan", "Power plan", ["Balanced", "High performance", "Power saver"])],
            Body = """
                $id = @{ 'Balanced' = 'SCHEME_BALANCED'; 'High performance' = 'SCHEME_MIN'; 'Power saver' = 'SCHEME_MAX' }[$plan]
                & powercfg.exe /setactive $id
                if ($LASTEXITCODE) { exit $LASTEXITCODE }
                & powercfg.exe /getactivescheme
                """,
        },
        new("wake-on-lan", "Enable Wake-on-LAN")
        {
            About = "Allows the wired network adapter to wake the computer from sleep and shutdown, and disables Fast "
                + "startup, which prevents many adapters from waking a shut-down computer. Wake-on-LAN must also be "
                + "enabled in the BIOS.",
            Body = """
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
                """,
        },
        new("startup-programs", "Startup programs")
        {
            About = "Lists the programs that start with Windows. Read-only.",
            Body = """
                Get-CimInstance Win32_StartupCommand | Sort-Object User, Name | Format-Table Name, User, Command -AutoSize | Out-String -Width 250
                """,
        },
    ];
}
