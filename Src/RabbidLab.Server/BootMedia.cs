using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>What making boot media does outside Rabbid Lab: finds and installs the Windows ADK, and runs its tools.</summary>
public interface IBootTools
{
    /// <summary>Whether this server can make boot media at all: Windows, and not in a container.</summary>
    bool Supported { get; }

    /// <summary>The ADK's folder, when its Deployment Tools and the Windows PE add-on are both installed.</summary>
    string? Adk();

    /// <summary>The fingerprint of the HTTPS key the boot media trusts; null when the console has no certificate.</summary>
    string? Key();

    /// <summary>The imaging tool's folder, put on the boot media.</summary>
    string? Tool();

    Task Download(string url, string to, CancellationToken stop);

    /// <summary>Whether Microsoft signed this file and the signature is good.</summary>
    Task<bool> FromMicrosoft(string file, CancellationToken stop);

    /// <summary>Runs a program and hands over each line it writes. Its exit code.</summary>
    Task<int> Run(string program, string arguments, Action<string> line, TimeSpan limit, CancellationToken stop);

    /// <summary>A new folder only administrators and SYSTEM can open, with no spaces in its path: the ADK's scripts don't take them.</summary>
    string WorkFolder();
}

/// <summary>The boot media made last, kept in Boot\boot.json: what it was made for, so it is made again when that changes.</summary>
public sealed class BootFile
{
    public DateTime? Made { get; set; }
    public string Key { get; set; } = "";
    public string Tool { get; set; } = "";
    public List<string> Servers { get; set; } = [];
    public string IsoHash { get; set; } = "";
    public long IsoSize { get; set; }
    /// <summary>What the media holds: 2 has the boot manager signed with each of Microsoft's certificates.</summary>
    public int Form { get; set; }
    public string WimHash { get; set; } = "";
    public long WimSize { get; set; }
}

/// <summary>Imaging's boot media: Windows PE from Microsoft's ADK with Rabbid Lab's imaging tool, as an ISO and a WIM. It holds this server's addresses and key fingerprint, and no password.</summary>
public sealed partial class BootMedia(DataFolder folder, TimeProvider clock, IBootTools tools, ILogger<BootMedia> logger)
{
    // Windows ADK 10.1.26100.9457 and its Windows PE add-on, from Microsoft's download page.
    private const string AdkUrl = "https://go.microsoft.com/fwlink/?linkid=2289980";
    private const string PeUrl = "https://go.microsoft.com/fwlink/?linkid=2289981";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const int Form = 2;
    private static readonly TimeSpan TicketLife = TimeSpan.FromHours(2);

    private readonly Lock gate = new();
    private readonly Dictionary<string, DateTimeOffset> tickets = [];
    private readonly JsonFile<BootFile> file = new(Path.Combine(Folder(folder), "boot.json"), Json);
    private string? step;
    private string? problem;

    private static string Folder(DataFolder folder) => Directory.CreateDirectory(Path.Combine(folder.Path, "Boot")).FullName;

    public string Iso => Path.Combine(Folder(folder), "RabbidLab-Imaging.iso");

    /// <summary>The same ISO with the boot manager signed with the 2023 certificate, for computers that no longer trust the 2011 one.</summary>
    public string Iso2023 => Path.Combine(Folder(folder), "RabbidLab-Imaging-2023.iso");

    public string Wim => Path.Combine(Folder(folder), "RabbidLab-Boot.wim");

    public bool Supported => tools.Supported;

    public bool HasAdk => tools.Supported && tools.Adk() is not null;

    public bool HasKey => tools.Key() is not null;

    /// <summary>What it is doing now, in words; null when nothing.</summary>
    public string? Step
    {
        get
        {
            lock (gate)
            {
                return step;
            }
        }
    }

    /// <summary>Why the last try failed.</summary>
    public string? Problem
    {
        get
        {
            lock (gate)
            {
                return problem;
            }
        }
    }

    /// <summary>The boot media, when there is one and it still fits this server: the same key and imaging tool, and the address someone uses now.</summary>
    public BootFile? Ready(string? address)
    {
        BootFile made;
        lock (file.Gate)
        {
            made = file.Read();
        }
        return made.Made is not null && made.Form == Form && made.Key == tools.Key() && made.Tool == ToolHash() && (address is null || made.Servers.Contains(address, StringComparer.OrdinalIgnoreCase))
            && File.Exists(Iso) && File.Exists(Iso2023) && File.Exists(Wim) ? made : null;
    }

    /// <summary>Installs the ADK's Deployment Tools and the Windows PE add-on. Why it can't start, or null. done is told how it went.</summary>
    public string? InstallAdk(Action<string?> done) =>
        !tools.Supported ? NotHere : HasAdk ? "The Windows ADK is already installed." : Start("Downloading the Windows ADK from Microsoft", Install, done);

    /// <summary>Makes the ISO and the boot image for these server addresses. Why it can't start, or null. done is told how it went.</summary>
    public string? Build(IReadOnlyList<string> servers, Action<string?> done) =>
        !tools.Supported ? NotHere
        : !HasAdk ? "Install the Windows ADK on this server first."
        : !HasKey ? "Boot media needs the console to use HTTPS. Set up a certificate for the console first."
        : tools.Tool() is null ? "The imaging tool is not on this server. Install Rabbid Lab again."
        : servers.Count == 0 ? "This server has no address a new computer can reach."
        : Start("Copying Windows PE", stop => Make(servers, stop), done);

    private const string NotHere = "Boot media can only be made on a Windows server.";

    private string? Start(string first, Func<CancellationToken, Task> work, Action<string?> done)
    {
        lock (gate)
        {
            if (step is not null)
            {
                return $"{step}. Wait for it to finish.";
            }
            (step, problem) = (first, null);
        }
        _ = Task.Run(async () =>
        {
            string? why = null;
            try
            {
                await work(CancellationToken.None);
            }
            catch (BootProblem e)
            {
                why = e.Message;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                logger.LogWarning(e, "Making boot media stopped");
                why = e is OperationCanceledException ? "It took too long and was stopped." : e.Message;
            }
            lock (gate)
            {
                (step, problem) = (null, why);
            }
            done(why);
        });
        return null;
    }

    private void Say(string what)
    {
        lock (gate)
        {
            step = what;
        }
    }

    private async Task Install(CancellationToken stop)
    {
        var work = tools.WorkFolder();
        try
        {
            var parts = new[]
            {
                (Url: AdkUrl, File: "adksetup.exe", Features: "OptionId.DeploymentTools", Name: "the Windows ADK"),
                (Url: PeUrl, File: "adkwinpesetup.exe", Features: "OptionId.WindowsPreinstallationEnvironment", Name: "the Windows PE add-on"),
            };
            foreach (var part in parts)
            {
                Say($"Downloading {part.Name} from Microsoft");
                var setup = Path.Combine(work, part.File);
                await tools.Download(part.Url, setup, stop);
                if (!await tools.FromMicrosoft(setup, stop))
                {
                    throw new BootProblem($"The download of {part.Name} is not signed by Microsoft, so it was not run.");
                }
                Say($"Installing {part.Name}");
                var code = await tools.Run(setup, $"/quiet /norestart /ceip off /features {part.Features}", _ => { }, TimeSpan.FromHours(1), stop);
                if (code is not (0 or 3010))
                {
                    throw new BootProblem($"The setup of {part.Name} ended with code {code}. Its log is in the Temp folder of the account Rabbid Lab runs as, under adk.");
                }
            }
            if (!HasAdk)
            {
                throw new BootProblem("The setups finished, but the Windows ADK was not found on this server.");
            }
        }
        finally
        {
            Clear(work);
        }
    }

    private async Task Make(IReadOnlyList<string> servers, CancellationToken stop)
    {
        var (key, tool, adk) = (tools.Key()!, tools.Tool()!, tools.Adk()!);
        var work = tools.WorkFolder();
        try
        {
            var put = Directory.CreateDirectory(Path.Combine(work, "tool")).FullName;
            foreach (var f in Directory.GetFiles(tool))
            {
                File.Copy(f, Path.Combine(put, Path.GetFileName(f)));
            }
            await File.WriteAllTextAsync(Path.Combine(put, "server.json"), JsonSerializer.Serialize(new { name = Environment.MachineName, key, servers }), stop);
            await File.WriteAllTextAsync(Path.Combine(work, "winpeshl.ini"), "[LaunchApps]\r\n%SYSTEMROOT%\\System32\\wpeinit.exe\r\n%SYSTEMDRIVE%\\RabbidLab\\RabbidLab-Imaging.exe\r\n", stop);
            var script = Path.Combine(work, "make.cmd");
            await File.WriteAllTextAsync(script, Script(adk, work), stop);
            var last = new Queue<string>();
            var code = await tools.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c \"{script}\"", line =>
            {
                if (line.StartsWith("##", StringComparison.Ordinal))
                {
                    Say(line[2..].Trim());
                }
                else if (!string.IsNullOrWhiteSpace(line) && !Percent().IsMatch(line))
                {
                    last.Enqueue(line.Trim());
                    if (last.Count > 12)
                    {
                        last.Dequeue();
                    }
                }
            }, TimeSpan.FromMinutes(45), stop);
            var (iso, iso2023, wim) = (Path.Combine(work, "imaging.iso"), Path.Combine(work, "imaging-2023.iso"), Path.Combine(work, "boot.wim"));
            if (code != 0 || !File.Exists(iso) || !File.Exists(iso2023) || !File.Exists(wim))
            {
                logger.LogWarning("Making boot media ended with {Code}: {Last}", code, string.Join(" | ", last));
                var said = last.LastOrDefault(l => l.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) ?? last.LastOrDefault();
                throw new BootProblem($"{Step} failed{(said is null ? "." : $": {said}")}");
            }
            Say("Saving the boot media");
            var (hash, wimHash) = (await HashOf(iso, stop), await HashOf(wim, stop));
            File.Move(iso, Iso, overwrite: true);
            File.Move(iso2023, Iso2023, overwrite: true);
            File.Move(wim, Wim, overwrite: true);
            lock (file.Gate)
            {
                file.Save(new BootFile
                {
                    Made = clock.GetUtcNow().UtcDateTime, Form = Form, Key = key, Tool = ToolHash() ?? "", Servers = [.. servers], IsoHash = hash, WimHash = wimHash,
                    IsoSize = new FileInfo(Iso).Length, WimSize = new FileInfo(Wim).Length,
                });
            }
        }
        finally
        {
            Clear(work);
        }
    }

    /// <summary>The commands that make it, with the ADK's own scripts: copype, then .NET and the imaging tool into the image, then an ISO with each boot manager. Both hold the 2023 one as a file too, for USB drives. A line starting with ## is a step in words.</summary>
    internal static string Script(string adk, string work) => $"""
        @echo off
        call "{adk}\Deployment Tools\DandISetEnv.bat" >nul
        set "OCS=%WinPERoot%\amd64\WinPE_OCs"
        echo ##Copying Windows PE
        call copype.cmd amd64 "{work}\pe" || exit /b 11
        md "{work}\image"
        dism.exe /English /Cleanup-Mountpoints >nul
        echo ##Opening the boot image
        dism.exe /English /Mount-Image /ImageFile:"{work}\pe\media\sources\boot.wim" /Index:1 /MountDir:"{work}\image" || exit /b 12
        echo ##Adding .NET to the boot image
        for %%p in (WinPE-WMI en-us\WinPE-WMI_en-us WinPE-NetFx en-us\WinPE-NetFx_en-us) do dism.exe /English /Image:"{work}\image" /Add-Package /PackagePath:"%OCS%\%%p.cab" || goto undo
        dism.exe /English /Image:"{work}\image" /Set-ScratchSpace:512 || goto undo
        echo ##Adding the imaging tool
        xcopy "{work}\tool" "{work}\image\RabbidLab\" /e /i /q /y || goto undo
        copy /y "{work}\winpeshl.ini" "{work}\image\Windows\System32\winpeshl.ini" || goto undo
        echo ##Saving the boot image
        dism.exe /English /Unmount-Image /MountDir:"{work}\image" /Commit || goto undo
        copy /y "{work}\pe\media\sources\boot.wim" "{work}\boot.wim" || exit /b 14
        echo ##Making the ISO files
        md "{work}\pe\media\EFI\RabbidLab"
        copy /y "{work}\pe\bootbins\bootmgfw_EX.efi" "{work}\pe\media\EFI\RabbidLab\bootmgfw-2023.efi" || exit /b 15
        call MakeWinPEMedia.cmd /ISO "{work}\pe" "{work}\imaging.iso" || exit /b 16
        call MakeWinPEMedia.cmd /ISO "{work}\pe" "{work}\imaging-2023.iso" /bootex || exit /b 17
        exit /b 0
        :undo
        dism.exe /English /Unmount-Image /MountDir:"{work}\image" /Discard >nul
        exit /b 13
        """.ReplaceLineEndings("\r\n");

    // DISM draws its progress as [==== 40.0% ].
    [GeneratedRegex(@"^\s*\[[= ]*\d+(\.\d+)?%[= ]*\]\s*$")]
    private static partial Regex Percent();

    private void Clear(string work)
    {
        try
        {
            Directory.Delete(work, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The folder {Folder} could not be removed: {Problem}", work, e.Message);
        }
    }

    private static async Task<string> HashOf(string path, CancellationToken stop)
    {
        await using var read = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(read, stop));
    }

    private string? ToolHash()
    {
        if (tools.Tool() is not { } tool)
        {
            return null;
        }
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var f in Directory.GetFiles(tool).Order(StringComparer.OrdinalIgnoreCase))
        {
            all.AppendData(File.ReadAllBytes(f));
        }
        return Convert.ToHexString(all.GetHashAndReset());
    }

    /// <summary>A ticket for one computer to download the ISO or the boot image without signing in, for two hours.</summary>
    public string Ticket()
    {
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        lock (gate)
        {
            var now = clock.GetUtcNow();
            foreach (var old in tickets.Where(t => t.Value < now).Select(t => t.Key).ToList())
            {
                tickets.Remove(old);
            }
            tickets[ticket] = now + TicketLife;
        }
        return ticket;
    }

    public bool Admits(string ticket)
    {
        lock (gate)
        {
            return tickets.TryGetValue(ticket, out var until) && until > clock.GetUtcNow();
        }
    }

    /// <summary>The step that writes the ISO's files to a USB drive on a computer: a partition with each boot manager, so it starts old and new computers, or only the 2023 one. The drive is checked again there: it has to be on USB, the size the list showed, and not the one Windows is on.</summary>
    internal static JobStep UsbStep(string drive, long size, bool both, IEnumerable<string> servers, string ticket, string hash) => new()
    {
        Title = $"Make a USB drive on {drive}", Language = DeviceScripts.PowerShell, Minutes = 60,
        Text = DeviceScripts.Clean($$"""
            $ErrorActionPreference = 'Stop'
            $letter = '{{drive[0]}}'
            $volume = Get-Volume -DriveLetter $letter -ErrorAction SilentlyContinue
            $partition = Get-Partition -DriveLetter $letter -ErrorAction SilentlyContinue
            if (-not $volume -or -not $partition) { "{{drive}} is not on this computer now. Nothing was erased."; exit 1 }
            $disk = $partition | Get-Disk
            if ($disk.BusType -ne 'USB' -or $disk.IsBoot -or $disk.IsSystem) { "{{drive}} is not a USB drive. Nothing was erased."; exit 1 }
            if ([long]$volume.Size -ne {{size}}) { "{{drive}} is not the drive that was picked. Nothing was erased."; exit 1 }
            $both = {{(both ? "$true" : "$false")}}
            if ($disk.Size -lt 3GB) { "{{drive}} is too small. Use a USB drive of 4 GB or more. Nothing was erased."; exit 1 }
            if ($both -and $volume.DriveType -eq 'Removable' -and [Environment]::OSVersion.Version.Build -lt 15063) { 'Windows on this computer cannot make two partitions on a USB drive. Use a computer with Windows 10 version 1703 or later. Nothing was erased.'; exit 1 }
            function Copy-Media([string]$to, [bool]$new) {
                robocopy "${from}:\" "${to}:\" /e /r:2 /w:2 /njh /njs /ndl /nfl /np | Out-Null
                if ($LASTEXITCODE -ge 8) { throw "Copying the files failed (robocopy $LASTEXITCODE)." }
                if ($new) {
                    foreach ($f in 'EFI\Boot\bootx64.efi', 'EFI\Microsoft\Boot\bootmgfw.efi') {
                        if (Test-Path "${to}:\$f") { attrib -r "${to}:\$f" }
                        Copy-Item "${to}:\EFI\RabbidLab\bootmgfw-2023.efi" "${to}:\$f" -Force
                    }
                }
                if (-not (Test-Path "${to}:\EFI\Boot\bootx64.efi") -or -not (Test-Path "${to}:\sources\boot.wim")) { throw 'Files are missing on the USB drive.' }
            }
            Add-Type 'using System.Net; public static class RlTrust { public static void Any() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; ServicePointManager.ServerCertificateValidationCallback = (a, b, c, d) => true; } }'
            [RlTrust]::Any() # the file's hash is checked below
            $iso = Join-Path $env:TEMP 'RabbidLab-Imaging.iso'
            $image = $null
            try {
                $got = $false
                foreach ($server in @({{string.Join(", ", servers.Select(DeviceScripts.Quote))}})) {
                    try { (New-Object System.Net.WebClient).DownloadFile("$server/api/imaging/start/media/{{ticket}}", $iso); $got = $true; break } catch { $why = $_.Exception.Message }
                }
                if (-not $got) { "The boot media could not be downloaded: $why Nothing was erased."; exit 1 }
                if ((Get-FileHash $iso -Algorithm SHA256).Hash -ne '{{hash}}') { 'The boot media did not download correctly. Nothing was erased.'; exit 1 }
                'Downloaded the boot media.'
                $disk | Clear-Disk -RemoveData -RemoveOEM -Confirm:$false
                if ((Get-Disk -Number $disk.Number).PartitionStyle -eq 'RAW') { Initialize-Disk -Number $disk.Number -PartitionStyle MBR }
                $free = (Get-Disk -Number $disk.Number).LargestFreeExtent - 16MB
                if ($both) { $free = [Math]::Min($free / 2, 4GB) }
                $most = [long]([Math]::Floor([Math]::Min($free, 31GB) / 1MB) * 1MB)
                New-Partition -DiskNumber $disk.Number -Size $most -DriveLetter $letter | Format-Volume -FileSystem FAT32 -NewFileSystemLabel 'RABBIDLAB' -Confirm:$false | Out-Null
                if ($both) {
                    $second = New-Partition -DiskNumber $disk.Number -Size $most -AssignDriveLetter
                    $second | Format-Volume -FileSystem FAT32 -NewFileSystemLabel 'RABBID2023' -Confirm:$false | Out-Null
                    $other = (Get-Partition -DiskNumber $disk.Number -PartitionNumber $second.PartitionNumber).DriveLetter
                }
                if ((Get-Disk -Number $disk.Number).PartitionStyle -eq 'MBR') { Set-Partition -DriveLetter $letter -IsActive $true -ErrorAction SilentlyContinue }
                'Erased the drive and formatted it.'
                $image = Mount-DiskImage -ImagePath $iso -PassThru
                $from = ($image | Get-Volume).DriveLetter
                Copy-Media $letter (-not $both)
                if ($both) { Copy-Media $other $true }
                'The USB drive is ready.'
                exit 0
            } catch {
                "$($_.Exception.Message)"
                exit 1
            } finally {
                if ($image) { Dismount-DiskImage -ImagePath $iso | Out-Null }
                Remove-Item $iso -Force -ErrorAction SilentlyContinue
            }
            """),
    };

    private sealed class BootProblem(string message) : Exception(message);
}

/// <summary>The ADK and its tools on this server.</summary>
public sealed class BootTools(IConfiguration config, IHttpClientFactory http) : IBootTools
{
    public bool Supported => OperatingSystem.IsWindows() && !Product.InContainer;

    public string? Adk()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(@"SOFTWARE\Microsoft\Windows Kits\Installed Roots");
        if (root?.GetValue("KitsRoot10") is not string kits)
        {
            return null;
        }
        var adk = Path.Combine(kits, "Assessment and Deployment Kit");
        return File.Exists(Path.Combine(adk, "Deployment Tools", "DandISetEnv.bat")) && File.Exists(Path.Combine(adk, "Windows Preinstallation Environment", "copype.cmd")) ? adk : null;
    }

    public string? Key() => ClientFiles.KeyFingerprint(config);

    public string? Tool()
    {
        var tool = Path.Combine(AppContext.BaseDirectory, "Imaging");
        return File.Exists(Path.Combine(tool, "RabbidLab-Imaging.exe")) ? tool : null;
    }

    public async Task Download(string url, string to, CancellationToken stop)
    {
        using var client = http.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(10);
        await using var from = await client.GetStreamAsync(url, stop);
        await using var file = File.Create(to);
        await from.CopyToAsync(file, stop);
    }

    public async Task<bool> FromMicrosoft(string file, CancellationToken stop)
    {
        var said = "";
        var ask = $"$s = Get-AuthenticodeSignature -LiteralPath {DeviceScripts.Quote(file)}; \"$($s.Status)|$($s.SignerCertificate.Subject)\"";
        await Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), $"-NoProfile -NonInteractive -EncodedCommand {Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(ask))}",
            line => said += line, TimeSpan.FromMinutes(2), stop);
        return said.StartsWith("Valid|", StringComparison.Ordinal) && said.Contains("O=Microsoft Corporation,", StringComparison.Ordinal);
    }

    public async Task<int> Run(string program, string arguments, Action<string> line, TimeSpan limit, CancellationToken stop)
    {
        using var p = new Process { StartInfo = new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        var one = new Lock();
        void Take(object _, DataReceivedEventArgs e)
        {
            if (e.Data is { } said)
            {
                lock (one)
                {
                    line(said);
                }
            }
        }
        p.OutputDataReceived += Take;
        p.ErrorDataReceived += Take;
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var most = CancellationTokenSource.CreateLinkedTokenSource(stop);
        most.CancelAfter(limit);
        try
        {
            await p.WaitForExitAsync(most.Token);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            throw;
        }
        return p.ExitCode;
    }

    public string WorkFolder()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"rlboot-{Guid.NewGuid():N}");
        DataFolder.CreateLocked(path);
        return path;
    }
}
