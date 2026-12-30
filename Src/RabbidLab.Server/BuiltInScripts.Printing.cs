namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    private static BuiltIn[] PrintingScripts =>
    [
        new("clear-print-queue", "Clear a stuck print queue")
        {
            About = "Stops the Print Spooler service, deletes the queued print jobs and starts the service again.",
            Body = """
                Stop-Service -Name Spooler -Force
                $jobs = Get-ChildItem "$env:windir\System32\spool\PRINTERS" -File -ErrorAction SilentlyContinue
                $jobs | Remove-Item -Force -ErrorAction SilentlyContinue
                Start-Service -Name Spooler
                "Cleared $(@($jobs).Count) file(s) from the print queue. The spooler is $((Get-Service Spooler).Status)."
                """,
        },
        new("old-print-jobs", "Delete old print jobs")
        {
            About = "Deletes print jobs that have waited too long. Newer ones still print.",
            Options = [Hours("Older than", 24)],
            Body = """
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
                """,
        },
        new("printers", "List printers")
        {
            About = "Lists each printer with its driver, port and status. Read-only.",
            Body = """
                Get-Printer | Sort-Object Name | Format-Table Name, DriverName, PortName, PrinterStatus, JobCount -AutoSize | Out-String -Width 200
                """,
        },
    ];
}
