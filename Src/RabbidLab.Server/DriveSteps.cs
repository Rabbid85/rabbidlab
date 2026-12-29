namespace RabbidLab.Server;

/// <summary>the scripts behind Free up space, Check for errors and Eject</summary>
public static class DriveSteps
{
    /// <summary>what Free up space can clear, only the Recycle Bin counts on a drive without Windows</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Parts =
    [
        ("updates", "Windows Update downloads"),
        ("recycle", "Recycle Bin, every user"),
        ("temp", "Temporary files"),
        ("delivery", "Delivery Optimization files"),
    ];

    private const string ClearRecycleBin = """
        Remove-Item -LiteralPath (Join-Path $drive '$Recycle.Bin') -Recurse -Force -ErrorAction SilentlyContinue
        'Emptied the Recycle Bin.'
        """;

    private const string ClearUpdates = """
        if ($windows) {
            Stop-Service wuauserv -Force -ErrorAction SilentlyContinue
            Remove-Item "$env:windir\SoftwareDistribution\Download\*" -Recurse -Force -ErrorAction SilentlyContinue
            Start-Service wuauserv -ErrorAction SilentlyContinue
            'Cleared Windows Update downloads.'
        }
        """;

    private const string ClearTemp = """
        if ($windows) {
            Remove-Item "$env:windir\Temp\*" -Recurse -Force -ErrorAction SilentlyContinue
            Get-ChildItem "$env:SystemDrive\Users" -Directory -ErrorAction SilentlyContinue | ForEach-Object {
                Remove-Item (Join-Path $_.FullName 'AppData\Local\Temp\*') -Recurse -Force -ErrorAction SilentlyContinue
            }
            'Cleared temporary files.'
        }
        """;

    private const string ClearDelivery = """
        if ($windows) {
            Delete-DeliveryOptimizationCache -Force -ErrorAction SilentlyContinue
            'Cleared Delivery Optimization files.'
        }
        """;

    /// <summary>the last line it prints is how much came free</summary>
    public static JobStep Clean(string drive, IReadOnlyCollection<string> parts)
    {
        var lines = new List<string>
        {
            $"$drive = '{drive}'",
            "$before = (Get-PSDrive $drive.TrimEnd(':')).Free",
            "$windows = $env:SystemDrive -eq $drive",
        };

        if (parts.Contains("recycle"))
        {
            lines.Add(ClearRecycleBin);
        }

        if (parts.Contains("updates"))
        {
            lines.Add(ClearUpdates);
        }

        if (parts.Contains("temp"))
        {
            lines.Add(ClearTemp);
        }

        if (parts.Contains("delivery"))
        {
            lines.Add(ClearDelivery);
        }

        lines.Add("$freed = ((Get-PSDrive $drive.TrimEnd(':')).Free - $before) / 1GB");
        lines.Add("'Freed {0:N1} GB on {1}.' -f [Math]::Max(0, $freed), $drive");
        return Step($"Free up space on {drive}", 30, string.Join("\n", lines));
    }

    /// <summary>only looks, people can keep using the drive</summary>
    public static JobStep Check(string drive) => Step($"Check {drive} for errors", 60, $$"""
        $result = Repair-Volume -DriveLetter '{{drive[0]}}' -Scan -ErrorAction Stop
        if ("$result" -eq 'NoErrorsFound') {
            'No errors were found on {{drive}}.'
        } else {
            "Windows found problems on {{drive}}: $result. Run Repair-Volume -DriveLetter {{drive[0]}} -OfflineScanAndFix to fix them."
            exit 1
        }
        """);

    /// <summary>same as Safely Remove</summary>
    public static JobStep Eject(string drive) => Step($"Eject {drive}", 2, $$"""
        $volume = Get-CimInstance Win32_Volume -Filter "DriveLetter='{{drive}}'"
        if (-not $volume) {
            '{{drive}} is not on this computer now.'
            exit 1
        }
        $done = Invoke-CimMethod -InputObject $volume -MethodName Dismount -Arguments @{ Force = $false; Permanent = $false }
        if ($done.ReturnValue -ne 0) {
            "{{drive}} is in use and was not ejected (code $($done.ReturnValue))."
            exit 1
        }
        '{{drive}} was ejected. It can be taken out.'
        """);

    private static JobStep Step(string title, int minutes, string script) => new()
    {
        Title = title,
        Language = DeviceScripts.PowerShell,
        Minutes = minutes,
        Text = DeviceScripts.Clean(script),
    };
}
