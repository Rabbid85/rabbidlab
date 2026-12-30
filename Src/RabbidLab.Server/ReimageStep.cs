using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what the script needs to know. Settings are the step's own, from the job</summary>
public sealed record ReimageOrder(
    string Setup,
    long ImageSize,
    IEnumerable<string> Servers,
    string Ticket,
    string BootHash,
    Dictionary<string, List<string>>? Settings);

/// <summary>a job's Reimage step. The script changes nothing until every check passed, only the imaging tool erases the disk</summary>
public static partial class ReimageStep
{
    /// <summary>exit code when it was left alone because somebody is signed in</summary>
    public const int WasSignedIn = 75;

    // names and values in jobs.json
    private const string SignedIn = "signedin";
    private const string Files = "files";
    private const string Warn = "warn";
    private const string Skip = "skip";
    private const string Now = "now";

    private const int WarnMinutes = 15;
    private const int UsualMinutes = 90;

    private static readonly string StopIfSignedIn =
        $$"""if ($who) { "$($who -join ', ') is signed in, so it was skipped. Nothing was changed."; exit {{WasSignedIn}} }""";

    /// <summary>why a step can't have these settings, or null</summary>
    public static string? SettingsProblem(Dictionary<string, List<string>>? settings)
    {
        if (ValueOf(settings, SignedIn) is not (null or Warn or Skip or Now))
        {
            return "Select what happens if someone is signed in.";
        }

        // an empty folder is a mistake, not somebody who wants the files erased
        var hasFolder = settings?.ContainsKey(Files) == true;
        return hasFolder && !SharedFolder().IsMatch(ValueOf(settings, Files) ?? "")
            ? "Enter the shared folder for user files as \\\\server\\share."
            : null;
    }

    /// <summary>the settings as they are saved</summary>
    public static Dictionary<string, List<string>> Kept(Dictionary<string, List<string>>? settings)
    {
        var kept = new Dictionary<string, List<string>> { [SignedIn] = [ValueOf(settings, SignedIn) ?? Warn] };
        if (ValueOf(settings, Files) is { } share)
        {
            kept[Files] = [share.TrimEnd('\\')];
        }

        return kept;
    }

    public static JobStep Make(ReimageOrder order)
    {
        var share = ValueOf(order.Settings, Files);
        return new JobStep
        {
            Title = $"Reimage with {order.Setup}",
            Language = DeviceScripts.PowerShell,
            Minutes = share is null ? UsualMinutes : DeviceScripts.MaxMinutes,
            Text = DeviceScripts.Clean(Script(order, share)),
        };
    }

    private static string Script(ReimageOrder order, string? share)
    {
        var (_, imageSize, servers, ticket, hash, settings) = order;
        var signedIn = ValueOf(settings, SignedIn) ?? Warn;
        var room = Installs.Room(imageSize);
        var leaveAlone = signedIn == Skip ? StopIfSignedIn : "";
        var warn = signedIn == Warn ? WarnPeople(share is not null) : "";
        var copyFiles = share is null ? "" : CopyFiles(share);
        return $$"""
            $ErrorActionPreference = 'Stop'
            $folder = "$env:SystemDrive\RabbidLabImaging"
            function Stop-Here([string]$why) { "$why Nothing was changed."; exit 1 }
            {{BootOnce.Checks("This is a server. Only Windows 10 and Windows 11 computers are reimaged.")}}
            if (-not (Get-NetAdapter | Where-Object { $_.Status -eq 'Up' -and $_.HardwareInterface -and "$($_.PhysicalMediaType) $($_.InterfaceDescription)" -notmatch '802\.11|Wi-?Fi|Wireless|Bluetooth' })) { Stop-Here 'It has no network cable connected, and Windows is installed over the cable.' }
            if (Get-CimInstance Win32_Battery | Where-Object { $_.BatteryStatus -eq 1 }) { Stop-Here 'It is running on its battery. Plug it in.' }
            $disk = Get-Partition -DriveLetter $env:SystemDrive[0] | Get-Disk
            if ("$($disk.BusType)" -in 'USB', 'SD', 'iSCSI', 'Fibre Channel', 'Spaces') { Stop-Here "Windows is on a $($disk.BusType) disk, which is not erased." }
            if ($disk.Size -lt {{room}}) { Stop-Here ('The disk is {0:N0} GB, and the image needs {1:N0} GB.' -f ($disk.Size / 1GB), ({{room}} / 1GB)) }
            if ((Get-Volume -DriveLetter $env:SystemDrive[0]).SizeRemaining -lt 2GB) { Stop-Here "$env:SystemDrive needs 2 GB free for the boot image." }
            $who = @(Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" | ForEach-Object { (Invoke-CimMethod $_ -MethodName GetOwner).User } | Sort-Object -Unique)
            {{leaveAlone}}
            $suspended = $false
            try {
                {{BootOnce.Download(new BootDownload(servers, ticket, hash))}}
                'Downloaded the boot image.'
                {{warn}}
                {{copyFiles}}
                [IO.File]::WriteAllText("$folder\install.json", '{"token":"{{DeviceJobs.SecretMark}}"}')
                $locked = $false
                try { $locked = "$((Get-BitLockerVolume -MountPoint $env:SystemDrive).ProtectionStatus)" -ne 'Off' } catch { $locked = "$(manage-bde.exe -status $env:SystemDrive | Out-String)" -match 'Protection On' }
                if ($locked) {
                    manage-bde.exe -protectors -disable $env:SystemDrive -RebootCount 2 | Out-Null
                    if ($LASTEXITCODE) { throw 'BitLocker could not be suspended for the restart.' }
                    $suspended = $true
                }
                {{BootOnce.Restart("RabbidLabImaging", "Rabbid Lab is installing Windows on this computer.")}}
                exit 0
            } catch {
                if ($suspended) { manage-bde.exe -protectors -enable $env:SystemDrive | Out-Null }
                Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
                "$($_.Exception.Message) Nothing was changed."
                exit 1
            }
            """;
    }

    private static string WarnPeople(bool isCopied) => $$"""
        if ($who) {
            $msg = "$env:windir\System32\msg.exe"
            if (-not (Test-Path $msg)) { $msg = "$env:windir\Sysnative\msg.exe" }
            $say = 'Windows is installed again on this computer in {{WarnMinutes}} minutes. Save your work and close your programs. {{(isCopied ? "Your files are copied first." : "Everything on this computer is erased.")}}'
            if (Test-Path $msg) { & $msg * /TIME:3600 $say 2>&1 | Out-Null }
            "Told $($who -join ', '). Waiting {{WarnMinutes}} minutes."
            Start-Sleep -Seconds {{WarnMinutes * 60}}
        }
        """;

    // no AppData, programs have those files open. What's only in OneDrive stays there
    private static string CopyFiles(string share) => $$"""
        $to = Join-Path {{DeviceScripts.Quote(share)}} "$env:COMPUTERNAME $(Get-Date -Format 'yyyy-MM-dd HHmm')"
        try { New-Item -ItemType Directory -Force $to | Out-Null } catch { throw "User files could not be copied to $($to): $($_.Exception.Message)" }
        foreach ($person in Get-ChildItem "$env:SystemDrive\Users" -Directory | Where-Object { $_.Name -notin 'Public', 'defaultuser0' }) {
            robocopy.exe $person.FullName (Join-Path $to $person.Name) /E /COPY:DAT /DCOPY:DAT /XJ /XA:O /R:2 /W:3 /XD AppData /XF NTUSER.* /NP /NFL /NDL /NJH /NJS | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "Some of $($person.Name)'s files could not be copied to $to (robocopy $LASTEXITCODE)." }
            "Copied $($person.Name)'s files to $to."
        }
        """;

    private static string? ValueOf(Dictionary<string, List<string>>? settings, string name) =>
        PlainText.Trimmed(settings?.GetValueOrDefault(name)?.FirstOrDefault());

    [GeneratedRegex("""^\\\\[^\\/:*?"<>|\x00-\x1f]{1,64}(\\[^\\/:*?"<>|\x00-\x1f]{1,80}){1,6}\\?$""")]
    private static partial Regex SharedFolder();
}
