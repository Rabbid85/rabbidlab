using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Windows being put on one computer from an image: a new computer someone approved, or one that a job reimages.</summary>
public sealed class Install
{
    public string Id { get; set; } = "";

    /// <summary>The name the computer gets.</summary>
    public string Computer { get; set; } = "";
    public string Setup { get; set; } = "";
    public string SetupName { get; set; } = "";
    public string Image { get; set; } = "";

    /// <summary>Its entry in Devices: known from the start when it is reimaged, and once its client connects when it is new.</summary>
    public string? Client { get; set; }

    /// <summary>It was approved under Imaging, New computers. Otherwise a job reimages it.</summary>
    public bool New { get; set; }

    /// <summary>The job run that reimages it, or the one with the setup's steps on a new computer.</summary>
    public string? Run { get; set; }

    public string? Serial { get; set; }
    public string? Model { get; set; }
    public string? Mac { get; set; }
    public string? Via { get; set; }
    public string? Address { get; set; }

    /// <summary>The disk to erase on a new computer with more than one, by number and size. Null for its only disk, or the one the old Windows is on.</summary>
    public int? Disk { get; set; }
    public long? DiskSize { get; set; }

    public string By { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime Heard { get; set; }
    public DateTime? Finished { get; set; }

    /// <summary>Lets the computers of a run download the boot image, which has nothing secret in it.</summary>
    public string? Ticket { get; set; }

    /// <summary>SHA-256 of the token the imaging tool, and then the new Windows' client, says who it is with. Empty once it failed.</summary>
    public string TokenHash { get; set; } = "";
    public string State { get; set; } = Installs.Waiting;
    public int Percent { get; set; }
    public string? Problem { get; set; }
}

public sealed class InstallsFile
{
    public List<Install> Installs { get; set; } = [];
}

/// <summary>The computers Windows is being put on, kept in installs.json. Each has a token that is given out once, and only its hash is kept.</summary>
public sealed partial class Installs(DataFolder folder, TimeProvider clock)
{
    public const string Waiting = "waiting"; // approved or sent to the computer; nothing has started
    public const string Restarting = "restarting"; // into the imaging tool
    public const string Erasing = "erasing";
    public const string Downloading = "downloading";
    public const string Applying = "applying";
    public const string Starting = "starting"; // the new Windows, for the first time
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Skipped = "skipped"; // left alone: it was off, or someone is signed in

    /// <summary>What the imaging tool says it is doing.</summary>
    private static readonly string[] Said = [Erasing, Downloading, Applying, Starting];

    /// <summary>Whether the imaging tool is at work or done, so its token may be the new Windows' and not the old one's.</summary>
    public static bool HasWindows(Install i) => Said.Contains(i.State);

    public const int Keep = 300;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    /// <summary>How long one may take, from Approve or Reimage to the new Windows connecting. A computer that is off has a day to come back.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromHours(48);

    // What a computer that is signed in to does (JobPart.Set on a Reimage step), and where user files go first.
    public const string SignedIn = "signedin";
    public const string Warn = "warn";
    public const string Skip = "skip";
    public const string Now = "now";
    public const string Files = "files";
    public const int WarnMinutes = 15;

    /// <summary>The step's exit code when the computer was left alone because someone is signed in.</summary>
    public const int WasSignedIn = 75;

    public const int MaxName = 15;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<InstallsFile> file = folder.Json<InstallsFile>("installs.json", Json);

    private DateTime Utc => clock.GetUtcNow().UtcDateTime;

    public static bool Going(Install i) => i.State is not (Done or Failed or Skipped);

    public IReadOnlyList<Install> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Installs.OrderByDescending(i => i.Started)];
        }
    }

    public Install? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Installs.FirstOrDefault(i => i.Id == id);
        }
    }

    /// <summary>The computers a job run reimages.</summary>
    public IReadOnlyList<Install> Of(string run)
    {
        lock (file.Gate)
        {
            return [.. file.Read().Installs.Where(i => !i.New && i.Run == run)];
        }
    }

    /// <summary>Adds one, and gives its token. The oldest finished ones past what's kept go.</summary>
    public string Begin(Install install)
    {
        var token = NewToken();
        lock (file.Gate)
        {
            var f = file.Read();
            (install.Id, install.TokenHash, install.State, install.Started, install.Heard) = (Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(), HashOf(token), Waiting, Utc, Utc);
            f.Installs.Insert(0, install);
            var old = f.Installs.Where(i => !Going(i)).Where((i, n) => n >= Keep || i.Finished < Utc - KeepFor).ToList();
            f.Installs.RemoveAll(old.Contains);
            file.Save(f);
        }
        return token;
    }

    /// <summary>A new token for one that has not started, in place of the one before: the new computer asks until it has it. Null when it has started or is over.</summary>
    public string? Renew(string id)
    {
        var token = NewToken();
        return Change(id, i => i.State == Waiting, i => (i.TokenHash, i.Heard) = (HashOf(token), Utc)) is null ? null : token;
    }

    /// <summary>The one this token is for, while it goes on.</summary>
    public Install? ByToken(string? token)
    {
        if (token is not { Length: 64 })
        {
            return null;
        }
        var hash = Encoding.ASCII.GetBytes(HashOf(token));
        lock (file.Gate)
        {
            return file.Read().Installs.FirstOrDefault(i => Going(i) && Utc - i.Started < Life && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(i.TokenHash), hash));
        }
    }

    /// <summary>The one a joining client has the token of: while it goes on, and for an hour after, in case the answer to its first join got lost.</summary>
    public Install? ForJoin(string? token)
    {
        if (token is not { Length: 64 })
        {
            return null;
        }
        var hash = Encoding.ASCII.GetBytes(HashOf(token));
        lock (file.Gate)
        {
            return file.Read().Installs.FirstOrDefault(i => (HasWindows(i) || i.State == Done && Utc - i.Finished < TimeSpan.FromHours(1)) && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(i.TokenHash), hash));
        }
    }

    /// <summary>What the imaging tool is doing now. The first word from it is that it has started, whatever the job before it said.</summary>
    public void Say(string id, string? state, int percent) =>
        Change(id, Going, i => (i.State, i.Percent, i.Heard) = (Said.Contains(state) ? state! : i.State, Math.Clamp(percent, 0, 100), Utc));

    /// <summary>The computer took its job and is restarting into the imaging tool.</summary>
    public void Restarted(string id) => Change(id, i => i.State == Waiting, i => (i.State, i.Heard) = (Restarting, Utc));

    public void SetRun(string id, string run) => Change(id, _ => true, i => i.Run = run);

    public Install? Fail(string id, string why) => End(id, Failed, why);

    /// <summary>It was left as it is.</summary>
    public Install? Leave(string id, string why) => End(id, Skipped, why);

    private Install? End(string id, string state, string why) => Change(id, Going, i => (i.State, i.Problem, i.Finished, i.TokenHash) = (state, why.Length > 500 ? why[..500] : why, Utc, ""));

    /// <summary>Whether a computer waiting to be reimaged has this ticket for the boot image.</summary>
    public bool Admits(string ticket)
    {
        lock (file.Gate)
        {
            return ticket.Length == 48 && file.Read().Installs.Any(i => i.State == Waiting && i.Ticket == ticket);
        }
    }

    public static string NewTicket() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    /// <summary>The new Windows' client connected with the token. Nothing but its join takes the token any more.</summary>
    public Install? Joined(string id, string client) => Change(id, Going, i => (i.State, i.Client, i.Finished) = (Done, client, Utc));

    public Install? Remove(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Installs.FirstOrDefault(i => i.Id == id) is not { } gone)
            {
                return null;
            }
            f.Installs.Remove(gone);
            file.Save(f);
            return gone;
        }
    }

    /// <summary>A new computer started from the boot media again: what became of the try before, for its new line in the list, which takes the old one's place. Null when there was none.</summary>
    public string? StartedAgain(string serial, string? mac)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var before = f.Installs.Where(i => i.New && i.State != Done && i.Serial == serial && i.Mac == mac).ToList();
            // Windows is on its disk, and it started from the boot media all the same: the install still waits for that Windows.
            if (before.Any(i => i.State == Starting))
            {
                return "Windows was installed, and then it started from the boot media again. Remove the boot media and restart it.";
            }
            if (before.Count > 0)
            {
                f.Installs.RemoveAll(before.Contains);
                file.Save(f);
            }
            var last = before.MaxBy(i => i.Started);
            return last is null ? null : last.Problem ?? $"It started again while it was {Doing(last)}.";
        }
    }

    /// <summary>The computers in Devices that Windows is being installed on.</summary>
    public IReadOnlySet<string> Busy()
    {
        lock (file.Gate)
        {
            return file.Read().Installs.Where(i => Going(i) && i.Client is not null).Select(i => i.Client!).ToHashSet();
        }
    }

    /// <summary>Gives up on computers that went quiet. The ones it gave up on now.</summary>
    public IReadOnlyList<Install> Sweep()
    {
        List<Install> quiet;
        lock (file.Gate)
        {
            quiet = [.. file.Read().Installs.Where(i => Going(i) && Utc - i.Heard > Patience(i))];
        }
        return [.. quiet.Select(i => Fail(i.Id, i.State switch
        {
            Waiting => "The computer did not start installing.",
            Restarting => "The computer restarted and never connected from the imaging tool. If its Windows is running, nothing on it was changed.",
            Starting => "Windows is on the disk, but its client has not connected. Check that the computer is on and on the network. If it is pending approval in Devices, approve it there.",
            _ => $"The computer stopped responding while it was {Doing(i)}. Start it from boot media to try again.",
        })).OfType<Install>()];
    }

    private static TimeSpan Patience(Install i) => i.State switch
    {
        Waiting => i.New ? TimeSpan.FromHours(1) : Life,
        Starting => TimeSpan.FromHours(2),
        _ => TimeSpan.FromHours(1),
    };

    /// <summary>What it is doing, in words that go after "it is".</summary>
    public static string Doing(Install i) => i.State switch
    {
        Waiting => "getting ready",
        Restarting => "restarting into the imaging tool",
        Erasing => "erasing the disk",
        Downloading => $"downloading the image, {i.Percent}%",
        Applying => $"applying the image, {i.Percent}%",
        Starting => "starting Windows for the first time",
        Done => "done",
        _ => "stopped",
    };

    private Install? Change(string id, Func<Install, bool> when, Action<Install> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Installs.FirstOrDefault(i => i.Id == id) is not { } i || !when(i))
            {
                return null;
            }
            change(i);
            file.Save(f);
            return i;
        }
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    /// <summary>Why Windows is never put on this computer, or null: a server, or the computer this console runs on.</summary>
    public static string? Never(Client c) => DcSettings.KindOf(c.Os) == "server" ? $"{c.Computer} is a server"
        : string.Equals(c.Computer.Split('.')[0], Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? $"{Product.Title} runs on {c.Computer}" : null;

    /// <summary>Why a computer can't have this name, or null: what Windows and Active Directory allow.</summary>
    public static string? NameProblem(string name) => name.Length == 0 ? "Enter a name for the computer."
        : name.Length > MaxName ? $"Computer names can be up to {MaxName} characters."
        : !Plain().IsMatch(name) || name.All(char.IsAsciiDigit) ? "Computer names can have letters, digits and hyphens. They cannot start or end with a hyphen or be only digits." : null;

    /// <summary>Why a Reimage step can't be set like this, or null.</summary>
    public static string? SetProblem(Dictionary<string, List<string>>? set)
    {
        if (Of(set, SignedIn) is { } signedIn && signedIn is not (Warn or Skip or Now))
        {
            return "Select what happens if someone is signed in.";
        }
        // A folder left empty is not a wish to erase them.
        return set?.ContainsKey(Files) == true && !Share().IsMatch(Of(set, Files) ?? "") ? "Enter the shared folder for user files as \\\\server\\share." : null;
    }

    /// <summary>A Reimage step's settings as they are kept.</summary>
    public static Dictionary<string, List<string>> Kept(Dictionary<string, List<string>>? set)
    {
        var kept = new Dictionary<string, List<string>> { [SignedIn] = [Of(set, SignedIn) ?? Warn] };
        if (Of(set, Files) is { } to)
        {
            kept[Files] = [to.TrimEnd('\\')];
        }
        return kept;
    }

    private static string? Of(Dictionary<string, List<string>>? set, string key) => set?.GetValueOrDefault(key)?.FirstOrDefault()?.Trim() is { Length: > 0 } v ? v : null;

    /// <summary>How big a disk has to be: the image as it is downloaded, next to what it unpacks to.</summary>
    public static long Room(long image) => image * 7 / 2 + 10L * 1024 * 1024 * 1024;

    [GeneratedRegex("^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?$")]
    private static partial Regex Plain();

    [GeneratedRegex("""^\\\\[^\\/:*?"<>|\x00-\x1f]{1,64}(\\[^\\/:*?"<>|\x00-\x1f]{1,80}){1,6}\\?$""")]
    private static partial Regex Share();

    /// <summary>The step on a computer that is reimaged: checks it, gets the boot image, copies the user files when it is asked to, and restarts once into the imaging tool, which finds the token on the drive. Nothing is changed until every check passes, and the disk is erased only by the imaging tool.</summary>
    public static JobStep Step(string setup, long image, IEnumerable<string> servers, string ticket, string hash, Dictionary<string, List<string>>? set)
    {
        var signedIn = Of(set, SignedIn) ?? Warn;
        var files = Of(set, Files);
        return new()
        {
            Title = $"Reimage with {setup}", Language = DeviceScripts.PowerShell, Minutes = files is null ? 90 : DeviceScripts.MaxMinutes,
            Text = DeviceScripts.Clean($$"""
                $ErrorActionPreference = 'Stop'
                $folder = "$env:SystemDrive\RabbidLabImaging"
                function Stop-Here([string]$why) { "$why Nothing was changed."; exit 1 }
                {{BootOnce.Checks("This is a server. Only Windows 10 and Windows 11 computers are reimaged.")}}
                if (-not (Get-NetAdapter | Where-Object { $_.Status -eq 'Up' -and $_.HardwareInterface -and "$($_.PhysicalMediaType) $($_.InterfaceDescription)" -notmatch '802\.11|Wi-?Fi|Wireless|Bluetooth' })) { Stop-Here 'It has no network cable connected, and Windows is installed over the cable.' }
                if (Get-CimInstance Win32_Battery | Where-Object { $_.BatteryStatus -eq 1 }) { Stop-Here 'It is running on its battery. Plug it in.' }
                $disk = Get-Partition -DriveLetter $env:SystemDrive[0] | Get-Disk
                if ("$($disk.BusType)" -in 'USB', 'SD', 'iSCSI', 'Fibre Channel', 'Spaces') { Stop-Here "Windows is on a $($disk.BusType) disk, which is not erased." }
                if ($disk.Size -lt {{Room(image)}}) { Stop-Here ('The disk is {0:N0} GB, and the image needs {1:N0} GB.' -f ($disk.Size / 1GB), ({{Room(image)}} / 1GB)) }
                if ((Get-Volume -DriveLetter $env:SystemDrive[0]).SizeRemaining -lt 2GB) { Stop-Here "$env:SystemDrive needs 2 GB free for the boot image." }
                $who = @(Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" | ForEach-Object { (Invoke-CimMethod $_ -MethodName GetOwner).User } | Sort-Object -Unique)
                {{(signedIn == Skip ? $"if ($who) {{ \"$($who -join ', ') is signed in, so it was skipped. Nothing was changed.\"; exit {WasSignedIn} }}" : "")}}
                $suspended = $false
                try {
                    {{BootOnce.Download(servers, ticket, hash)}}
                    'Downloaded the boot image.'
                    {{(signedIn == Warn ? Warning(files is not null) : "")}}
                    {{(files is null ? "" : CopyFiles(files))}}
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
                """),
        };
    }

    // Tells whoever is signed in, and gives them time to save.
    private static string Warning(bool copied) => $$"""
        if ($who) {
            $msg = "$env:windir\System32\msg.exe"
            if (-not (Test-Path $msg)) { $msg = "$env:windir\Sysnative\msg.exe" }
            $say = 'Windows is installed again on this computer in {{WarnMinutes}} minutes. Save your work and close your programs. {{(copied ? "Your files are copied first." : "Everything on this computer is erased.")}}'
            if (Test-Path $msg) { & $msg * /TIME:3600 $say 2>&1 | Out-Null }
            "Told $($who -join ', '). Waiting {{WarnMinutes}} minutes."
            Start-Sleep -Seconds {{WarnMinutes * 60}}
        }
        """;

    // Each person's folder but AppData, whose files are in use and belong to the programs. Files that are only in OneDrive stay there.
    private static string CopyFiles(string to) => $$"""
        $to = Join-Path {{DeviceScripts.Quote(to)}} "$env:COMPUTERNAME $(Get-Date -Format 'yyyy-MM-dd HHmm')"
        try { New-Item -ItemType Directory -Force $to | Out-Null } catch { throw "User files could not be copied to $($to): $($_.Exception.Message)" }
        foreach ($person in Get-ChildItem "$env:SystemDrive\Users" -Directory | Where-Object { $_.Name -notin 'Public', 'defaultuser0' }) {
            robocopy.exe $person.FullName (Join-Path $to $person.Name) /E /COPY:DAT /DCOPY:DAT /XJ /XA:O /R:2 /W:3 /XD AppData /XF NTUSER.* /NP /NFL /NDL /NJH /NJS | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "Some of $($person.Name)'s files could not be copied to $to (robocopy $LASTEXITCODE)." }
            "Copied $($person.Name)'s files to $to."
        }
        """;
}
