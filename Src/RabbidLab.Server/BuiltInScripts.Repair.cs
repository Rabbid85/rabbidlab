namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] RepairScripts =>
    [
        new("repair-system-files", "Repair system files")
        {
            About = "Repairs the Windows image with DISM, then runs the System File Checker (sfc /scannow).",
            Minutes = 120,
            Body = """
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
                """,
        },
        new("check-disk", "Check a disk for errors")
        {
            About = "Scans a drive for file system errors while it is in use. The job fails if it finds errors and is set to "
                + "only report them.",
            Minutes = 120,
            Options =
            [
                new()
                {
                    Key = "drive",
                    Kind = ScriptOptions.Text,
                    Label = "Drive",
                    Hint = "C:",
                    Pattern = "^[A-Za-z]:$",
                    Value = ["C:"],
                },
                Pick("errors", "If it finds errors", ["Only report them", "Repair them at the next restart"]),
            ],
            Body = """
                if (-not (Test-Path "$drive\")) { "There is no drive $drive on this computer."; exit 1 }
                $found = "$(Repair-Volume -DriveLetter $drive.Substring(0, 1) -Scan -ErrorAction Stop)"
                "${drive}: $found"
                if ($found -eq 'NoErrorsFound') { exit 0 }
                if ($errors -eq 'Only report them') { exit 1 }
                & fsutil.exe dirty set $drive
                if ($LASTEXITCODE) { exit $LASTEXITCODE }
                'Windows checks and repairs the drive at the next restart.'
                """,
        },
        new("repair-wmi", "Repair the WMI repository")
        {
            About = "Checks the WMI repository and rebuilds it if it is damaged (winmgmt /salvagerepository).",
            Minutes = 15,
            Body = """
                & winmgmt.exe /verifyrepository
                & winmgmt.exe /salvagerepository
                if ($LASTEXITCODE) { exit $LASTEXITCODE }
                & winmgmt.exe /verifyrepository
                """,
        },
        new("sync-clock", "Sync the clock")
        {
            About = "Sets the clock from the computer's time source: its domain, or the time server set in Windows.",
            Body = """
                if ((Get-Service W32Time).Status -ne 'Running') { Start-Service W32Time }
                & w32tm.exe /resync /rediscover
                $code = $LASTEXITCODE
                "Time source: $(& w32tm.exe /query /source)"
                "The clock says $(Get-Date)."
                if ($code) { exit $code }
                """,
        },
        new("system-errors", "Errors in the System log")
        {
            About = "Lists the newest errors from the System event log, up to 50. Read-only.",
            Options = [Hours("From the last", 24)],
            Body = """
                $found = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; Level = 1, 2; StartTime = (Get-Date).AddHours(-$hours) } -MaxEvents 50 -ErrorAction SilentlyContinue)
                if (-not $found) { "No errors in the last $(if ($hours -eq 1) { "hour" } else { "$hours hours" })."; exit 0 }
                $found | Format-Table TimeCreated, ProviderName, Id, Message -Wrap
                """,
        },
    ];
}
