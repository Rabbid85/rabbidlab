using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>An image: a reference computer's Windows, generalized and captured, in a WIM file.</summary>
public sealed class WinImage
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public string? Os { get; set; }
    public string From { get; set; } = "";
    public string File { get; set; } = "";
    public long Size { get; set; }
    public string Hash { get; set; } = "";

    /// <summary>The software the reference computer had, by name.</summary>
    public List<string> Software { get; set; } = [];
    public string? By { get; set; }
    public DateTime Captured { get; set; }
}

/// <summary>A capture under way or failed: Sysprep on the reference computer, then its disk read and sent from Windows PE.</summary>
public sealed class ImageCapture
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Client { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? Os { get; set; }
    public List<string> Software { get; set; } = [];
    public string? By { get; set; }
    public DateTime Started { get; set; }
    public DateTime Heard { get; set; }

    /// <summary>The job that runs Sysprep on the reference computer.</summary>
    public string? Job { get; set; }

    /// <summary>SHA-256 of the token the reference computer sends with everything.</summary>
    public string TokenHash { get; set; } = "";
    public string State { get; set; } = Images.Preparing;
    public int Percent { get; set; }
    public string? Problem { get; set; }
    public string File { get; set; } = "";
}

public sealed class ImagesFile
{
    /// <summary>Where new images are saved; null for the Images folder in the data folder.</summary>
    public string? Folder { get; set; }
    public List<WinImage> Images { get; set; } = [];
    public List<ImageCapture> Captures { get; set; } = [];
}

/// <summary>Imaging's images and the captures under way, kept in images.json. The WIM files are in the folder set on the Images page.</summary>
public sealed partial class Images(DataFolder folder, TimeProvider clock)
{
    public const string Preparing = "preparing";
    public const string Capturing = "capturing";
    public const string Uploading = "uploading";
    public const string Failed = "failed";
    public const int MaxName = 80;
    public const int MaxAbout = 200;

    /// <summary>The most one piece of an image may be, and what the imaging tool sends.</summary>
    public const int Piece = 8 * 1024 * 1024;

    /// <summary>How long a capture may take, from Capture to the image's last piece.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<ImagesFile> file = folder.Json<ImagesFile>("images.json", Json);
    private readonly ConcurrentDictionary<string, bool> writing = [];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public string Folder
    {
        get
        {
            lock (file.Gate)
            {
                return file.Read().Folder ?? Path.Combine(folder.Path, "Images");
            }
        }
    }

    public IReadOnlyList<WinImage> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Images.OrderByDescending(i => i.Captured)];
        }
    }

    public IReadOnlyList<ImageCapture> Captures()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Captures.OrderByDescending(c => c.Started)];
        }
    }

    /// <summary>Saves new images in this folder from now on; empty for the data folder's own. Why it can't, or null.</summary>
    public string? SetFolder(string? path)
    {
        var to = path?.Trim().TrimEnd('\\', '/') ?? "";
        if (to.Length > 0)
        {
            if (to.Length > 200 || !Path.IsPathFullyQualified(to + Path.DirectorySeparatorChar))
            {
                return "Enter a full path, such as D:\\Images or \\\\server\\share.";
            }
            try
            {
                Directory.CreateDirectory(to);
                var test = Path.Combine(to, $"rabbidlab-{Guid.NewGuid():N}.tmp");
                System.IO.File.WriteAllText(test, "");
                System.IO.File.Delete(test);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return $"Rabbid Lab cannot save files there: {e.Message}";
            }
        }
        lock (file.Gate)
        {
            var f = file.Read();
            f.Folder = to.Length == 0 ? null : to;
            file.Save(f);
        }
        return null;
    }

    public string? NameProblem(string name, string? except = null)
    {
        if (name.Length is 0 or > MaxName)
        {
            return name.Length == 0 ? "Name is required." : $"Names can be up to {MaxName} characters.";
        }
        lock (file.Gate)
        {
            var f = file.Read();
            return f.Images.Any(i => i.Id != except && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)) || f.Captures.Any(c => c.State != Failed && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                ? $"An image named {name} already exists." : null;
        }
    }

    /// <summary>A capture of this computer begins. The token goes to the computer, and only its hash is kept. Why it can't, or null.</summary>
    public (ImageCapture? Capture, string? Token, string? Problem) Begin(string name, Client from, IEnumerable<string> software, string by)
    {
        if (NameProblem(name) is { } problem)
        {
            return (null, null, problem);
        }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Captures.Any(c => c.Client == from.Id && Going(c)))
            {
                return (null, null, $"An image of {from.Computer} is already being captured.");
            }
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            var slug = NotPlain().Replace(name, "-").Trim('-');
            var c = new ImageCapture
            {
                Id = id, Name = name, Client = from.Id, Computer = from.Computer, Os = from.Os, Software = [.. software], By = by, Started = Now, Heard = Now,
                TokenHash = HashOf(token), File = Path.Combine(f.Folder ?? Path.Combine(folder.Path, "Images"), $"{(slug.Length == 0 ? "Image" : slug)}-{id}.wim"),
            };
            f.Captures.RemoveAll(x => x.Client == from.Id && x.State == Failed);
            f.Captures.Add(c);
            file.Save(f);
            return (c, token, null);
        }
    }

    private bool Going(ImageCapture c) => c.State != Failed && Now - c.Started < Life;

    public void SetJob(string id, string job) => Change(id, c => c.Job = job);

    /// <summary>The capture this token is for, while it goes on.</summary>
    public ImageCapture? ByToken(string? token)
    {
        if (token is not { Length: 64 })
        {
            return null;
        }
        var hash = Encoding.ASCII.GetBytes(HashOf(token));
        lock (file.Gate)
        {
            return file.Read().Captures.FirstOrDefault(c => Going(c) && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c.TokenHash), hash));
        }
    }

    /// <summary>What the reference computer is doing now.</summary>
    public void Say(string id, string state, int percent) => Change(id, c => (c.State, c.Percent, c.Heard) = (state == Uploading ? Uploading : Capturing, Math.Clamp(percent, 0, 100), Now));

    public void Fail(string id, string why)
    {
        Change(id, c => (c.State, c.Problem, c.Heard) = (Failed, why.Length > 500 ? why[..500] : why, Now));
        if (Captures().FirstOrDefault(c => c.Id == id) is { } gone)
        {
            Drop(gone.File + ".part");
        }
    }

    private void Change(string id, Action<ImageCapture> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Captures.FirstOrDefault(c => c.Id == id) is { } c)
            {
                change(c);
                file.Save(f);
            }
        }
    }

    /// <summary>How much of the image is here.</summary>
    public static long At(ImageCapture c) => new FileInfo(c.File + ".part") is { Exists: true } part ? part.Length : 0;

    /// <summary>Adds a piece at the end. False when it belongs somewhere else, or another one is being written.</summary>
    public async Task<bool> Add(ImageCapture c, long at, Stream piece, CancellationToken stop)
    {
        if (!writing.TryAdd(c.Id, true))
        {
            return false;
        }
        try
        {
            if (at != At(c))
            {
                return false;
            }
            if (at == 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(c.File)!);
            }
            await using var to = new FileStream(c.File + ".part", FileMode.Append, FileAccess.Write, FileShare.Read);
            await piece.CopyToAsync(to, stop);
            return true;
        }
        finally
        {
            writing.TryRemove(c.Id, out _);
        }
    }

    /// <summary>The last piece is here: checks the file against what was sent and adds it to the images. Why not, or null.</summary>
    public async Task<string?> Finish(ImageCapture c, long size, string hash, CancellationToken stop)
    {
        var part = c.File + ".part";
        if (At(c) != size || size == 0)
        {
            return "The image did not arrive whole.";
        }
        await using (var read = System.IO.File.OpenRead(part))
        {
            if (!string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(read, stop)), hash, StringComparison.OrdinalIgnoreCase))
            {
                return "The image changed on its way here.";
            }
        }
        System.IO.File.Move(part, c.File);
        lock (file.Gate)
        {
            var f = file.Read();
            f.Captures.RemoveAll(x => x.Id == c.Id);
            f.Images.Add(new WinImage { Id = c.Id, Name = c.Name, Os = c.Os, From = c.Computer, File = c.File, Size = size, Hash = hash.ToUpperInvariant(), Software = c.Software, By = c.By, Captured = Now });
            file.Save(f);
        }
        return null;
    }

    public string? Edit(string id, string name, string? about)
    {
        if ((about?.Trim().Length ?? 0) > MaxAbout)
        {
            return $"The description can be up to {MaxAbout} characters.";
        }
        if (NameProblem(name, id) is { } problem)
        {
            return problem;
        }
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Images.FirstOrDefault(i => i.Id == id) is not { } image)
            {
                return "That image no longer exists.";
            }
            (image.Name, image.About) = (name, string.IsNullOrWhiteSpace(about) ? null : about.Trim());
            file.Save(f);
            return null;
        }
    }

    /// <summary>Deletes an image and its file, or takes a capture off the list with what arrived of it. Its name, or why it can't be deleted.</summary>
    public (string? Name, string? Problem) Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var (image, capture) = (f.Images.FirstOrDefault(i => i.Id == id), f.Captures.FirstOrDefault(c => c.Id == id));
            if (image is null && capture is null)
            {
                return (null, "That image no longer exists.");
            }
            var path = image?.File ?? capture!.File + ".part";
            if (Drop(path) is { } problem)
            {
                return (null, $"The file {path} could not be deleted: {problem}");
            }
            f.Images.RemoveAll(i => i.Id == id);
            f.Captures.RemoveAll(c => c.Id == id);
            file.Save(f);
            return (image?.Name ?? capture!.Name, null);
        }
    }

    private static string? Drop(string path)
    {
        try
        {
            System.IO.File.Delete(path);
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }

    private static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    /// <summary>A job's script as people see it: without a capture's token, which lets whoever has it send the image.</summary>
    public static string Shown(string text) => TokenIn().Replace(text, "{\"token\":\"(hidden)\"}");

    [GeneratedRegex("\\{\"token\":\"[0-9A-F]{64}\"\\}")]
    private static partial Regex TokenIn();

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex NotPlain();

    /// <summary>The step on the reference computer: checks it, gets the boot image, generalizes Windows with Sysprep, and restarts once into Rabbid Lab imaging. Nothing is changed until every check passes.</summary>
    internal static JobStep Step(string name, IEnumerable<string> servers, string ticket, string hash, string token) => new()
    {
        Title = $"Prepare the image {name}", Language = DeviceScripts.PowerShell, Minutes = 120,
        Text = DeviceScripts.Clean($$"""
            $ErrorActionPreference = 'Stop'
            $folder = "$env:SystemDrive\RabbidLabCapture"
            function Stop-Here([string]$why) { "$why Nothing was changed."; exit 1 }
            $os = Get-CimInstance Win32_OperatingSystem
            if ($os.ProductType -ne 1) { Stop-Here 'This is a server. Images are captured from Windows 10 and Windows 11.' }
            if (Get-Service 'RabbidLab*', 'Rabbid Lab*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch 'Client' }) { Stop-Here 'Rabbid Lab itself runs on this computer.' }
            if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { Stop-Here 'The boot image is for 64-bit Intel and AMD computers.' }
            $locked = $true
            try { $locked = "$((Get-BitLockerVolume -MountPoint $env:SystemDrive).VolumeStatus)" -ne 'FullyDecrypted' } catch { $locked = "$(manage-bde.exe -status $env:SystemDrive | Out-String)" -notmatch '\s0[.,]0\s?%' }
            if ($locked) { Stop-Here "BitLocker is on for $env:SystemDrive. Turn it off and wait until the drive is decrypted." }
            $disk = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$env:SystemDrive'"
            $needs = ($disk.Size - $disk.FreeSpace) * 0.7 + 3GB
            if ($disk.FreeSpace -lt $needs) { Stop-Here ('The image needs {0:N0} GB free on {1} while it is captured, and {2:N0} GB is free.' -f ($needs / 1GB), $env:SystemDrive, ($disk.FreeSpace / 1GB)) }
            $sdi = "$env:windir\Boot\DVD\EFI\boot.sdi"
            if (-not (Test-Path $sdi)) { Stop-Here 'Windows is missing the file boot.sdi.' }
            $changed = $false
            try {
                New-Item -ItemType Directory -Force $folder | Out-Null
                icacls.exe $folder /inheritance:r /grant '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
                Add-Type 'using System.Net; public static class RlTrust { public static void Any() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; ServicePointManager.ServerCertificateValidationCallback = (a, b, c, d) => true; } }'
                [RlTrust]::Any() # the file's hash is checked below
                $got = $false
                foreach ($server in @({{string.Join(", ", servers.Select(DeviceScripts.Quote))}})) {
                    try { (New-Object System.Net.WebClient).DownloadFile("$server/api/imaging/start/image/{{ticket}}", "$folder\boot.wim"); $got = $true; break } catch { $why = $_.Exception.Message }
                }
                if (-not $got) { throw "The boot image could not be downloaded: $why" }
                if ((Get-FileHash "$folder\boot.wim" -Algorithm SHA256).Hash -ne '{{hash}}') { throw 'The boot image did not download correctly.' }
                Copy-Item $sdi "$folder\boot.sdi"
                [IO.File]::WriteAllText("$folder\capture.json", '{"token":"{{token}}"}')
                'Downloaded the boot image. Running Sysprep.'
                $changed = $true
                Remove-Item "$env:windir\System32\Sysprep\Panther\setuperr.log" -ErrorAction SilentlyContinue
                Start-Process "$env:windir\System32\Sysprep\sysprep.exe" -ArgumentList '/generalize /oobe /quit /quiet' -Wait
                $state = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Setup\State').ImageState
                if ($state -ne 'IMAGE_STATE_GENERALIZE_RESEAL_TO_OOBE') {
                    $said = Get-Content "$env:windir\System32\Sysprep\Panther\setuperr.log" -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Error' } | Select-Object -First 3
                    throw "Sysprep did not finish: $(if ($said) { ($said -replace '^.*?SYSPRP\s*', '') -join ' ' } else { "Windows is in the state $state." })"
                }
                'Sysprep finished.'
                function Invoke-Bcd { $said = & bcdedit.exe @args | Out-String; if ($LASTEXITCODE) { throw "bcdedit: $($said.Trim())" }; $said }
                function New-Entry { [regex]::Match((Invoke-Bcd @args), '\{[0-9a-fA-F-]{36}\}').Value }
                $loader = if ((Invoke-Bcd /enum '{current}') -match 'winload\.efi') { 'winload.efi' } else { 'winload.exe' }
                $ram = New-Entry /create /d 'Rabbid Lab imaging' /device
                Invoke-Bcd /set $ram ramdisksdidevice "partition=$env:SystemDrive" | Out-Null
                Invoke-Bcd /set $ram ramdisksdipath '\RabbidLabCapture\boot.sdi' | Out-Null
                $entry = New-Entry /create /d 'Rabbid Lab imaging' /application osloader
                foreach ($what in 'device', 'osdevice') { Invoke-Bcd /set $entry $what "ramdisk=[$env:SystemDrive]\RabbidLabCapture\boot.wim,$ram" | Out-Null }
                Invoke-Bcd /set $entry path "\windows\system32\boot\$loader" | Out-Null
                Invoke-Bcd /set $entry systemroot '\windows' | Out-Null
                Invoke-Bcd /set $entry winpe yes | Out-Null
                Invoke-Bcd /set $entry detecthal yes | Out-Null
                Invoke-Bcd /bootsequence $entry | Out-Null
                shutdown.exe /r /t 20 /c 'Rabbid Lab is capturing an image of this computer.' | Out-Null
                'Restarting into Rabbid Lab imaging.'
                exit 0
            } catch {
                Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
                "$($_.Exception.Message)$(if (-not $changed) { ' Nothing was changed.' })"
                exit 1
            }
            """),
    };
}
