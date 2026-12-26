using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RabbidLab.Imaging;

/// <summary>What is said about an install, always with its token.</summary>
[DataContract]
internal sealed class InstallSay
{
    [DataMember(Name = "token")] public string Token { get; set; } = "";
    [DataMember(Name = "state", EmitDefaultValue = false)] public string? State { get; set; }
    [DataMember(Name = "percent", EmitDefaultValue = false)] public int? Percent { get; set; }
    [DataMember(Name = "why", EmitDefaultValue = false)] public string? Why { get; set; }
}

/// <summary>What the server says to install.</summary>
[DataContract]
internal sealed class InstallStart
{
    [DataMember(Name = "computer")] public string Computer { get; set; } = "";
    [DataMember(Name = "setup")] public string Setup { get; set; } = "";
    [DataMember(Name = "image")] public string Image { get; set; } = "";
    [DataMember(Name = "size")] public long Size { get; set; }
    [DataMember(Name = "hash")] public string Hash { get; set; } = "";
    [DataMember(Name = "room")] public long Room { get; set; }
    [DataMember(Name = "disk")] public int? Disk { get; set; }
    [DataMember(Name = "diskSize")] public long? DiskSize { get; set; }
}

/// <summary>Installs an image on this computer: a new one that was approved, or one with a token on its own drive that a job reimages. The disk is erased once the server, the disk and the download have been checked.</summary>
internal sealed class DiskInstall : IDisposable
{
    public const string FolderName = "RabbidLabImaging";

    private readonly Media media;
    private readonly string token;
    private readonly int? old; // the disk the old Windows is on, when this computer is reimaged
    private readonly int? test; // a virtual disk in a file, in a test
    private readonly HttpClient http;
    private string server = "";
    private bool erased;

    public DiskInstall(Media media, string token, int? old = null, int? test = null)
    {
        (this.media, this.token, this.old, this.test) = (media, token, old, test);
        http = Link.Client(media, _ => { }, TimeSpan.FromMinutes(1));
    }

    /// <summary>The install a job left on one of this computer's drives, when there is one.</summary>
    public static DiskInstall? Find(Media media)
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            try
            {
                using var file = File.OpenRead(Path.Combine(drive.RootDirectory.FullName, FolderName, "install.json"));
                var token = ((InstallSay) new DataContractJsonSerializer(typeof(InstallSay)).ReadObject(file)).Token;
                if (Disks.Of(drive.Name[0]) is { } disk)
                {
                    return new DiskInstall(media, token, disk);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
            {
                // Not on this drive.
            }
        }
        return null;
    }

    /// <summary>All of it. show is told what is happening. The last thing to show, and whether to restart: into the new Windows, or into the old one when nothing was changed.</summary>
    public async Task<(Say Say, bool Restart)> Run(Action<Say> show, CancellationToken stop)
    {
        try
        {
            if (await Begin(show, stop).ConfigureAwait(false) is not { } start)
            {
                Leave();
                return (new Say(server.Length == 0 ? $"{media.Name} did not answer" : "This was stopped in Rabbid Lab", Unchanged), old is not null);
            }
            var disk = Check(start);
            await Reachable(start, stop).ConfigureAwait(false);
            var at = InstallPlan.Letters(DriveInfo.GetDrives().Select(d => d.Name[0]));
            var title = $"Installing Windows on {start.Computer}";

            show(new Say(title, "Erasing the disk."));
            await Tell(new InstallSay { Token = token, State = "erasing" }, "say", stop).ConfigureAwait(false);
            erased = true;
            await Task.Run(() => Erase(disk, at), stop).ConfigureAwait(false);

            var windows = at.Windows + @":\";
            var image = Path.Combine(windows, "RabbidLabImage.wim");
            await Download(start, image, title, show, stop).ConfigureAwait(false);
            await Apply(start, image, windows, title, show, stop).ConfigureAwait(false);
            File.Delete(image);
            show(new Say(title, "Getting it ready for its first start."));
            await Task.Run(() => Boot(windows, at.System, at.Recovery), stop).ConfigureAwait(false);
            Prepare(start, windows);

            for (var i = 0; i < 10 && !await Tell(new InstallSay { Token = token, State = "starting", Percent = 100 }, "say", stop).ConfigureAwait(false); i++)
            {
                await Task.Delay(3000, stop).ConfigureAwait(false);
            }
            return (new Say($"Windows is installed on {start.Computer}", "Remove the boot media now. This computer restarts by itself.", $"{start.Setup} goes on in Rabbid Lab once Windows has started."), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            var why = erased ? e.Message : $"{e.Message} Nothing was changed.";
            for (var i = 0; i < 10 && !await Tell(new InstallSay { Token = token, Why = why }, "failed", stop).ConfigureAwait(false); i++)
            {
                await Task.Delay(3000, stop).ConfigureAwait(false);
            }
            Leave();
            return (new Say("Windows was not installed", why), old is not null && !erased);
        }
    }

    private const string Unchanged = "Nothing on this computer was changed.";

    // Finds the server and asks what to install. Null when the server doesn't know this install any more, or, with an old Windows to go back to, did not answer for 20 minutes.
    private async Task<InstallStart?> Begin(Action<Say> show, CancellationToken stop)
    {
        var until = DateTime.UtcNow.AddMinutes(20);
        while (old is null || DateTime.UtcNow < until)
        {
            foreach (var address in media.Servers)
            {
                try
                {
                    var (code, start) = await Link.Post<InstallStart>(http, address + "/api/imaging/start/install/begin", new InstallSay { Token = token }, stop).ConfigureAwait(false);
                    if (start is not null || code == HttpStatusCode.NotFound)
                    {
                        server = address;
                        return start;
                    }
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or SerializationException && !stop.IsCancellationRequested)
                {
                    // The next address, or the next round.
                }
            }
            show(new Say($"Looking for {media.Name}", "It has not answered yet. Check that this computer is on a network that can reach the server.", Unchanged));
            await Task.Delay(5000, stop).ConfigureAwait(false);
        }
        return null;
    }

    // The disk to erase, once it is sure to be the one that was meant.
    private int Check(InstallStart start)
    {
        var all = Disks.All();
        if (test is { } number)
        {
            return all.Any(d => d.Number == number && d.Bus == InstallPlan.InAFile) ? number : throw new InvalidOperationException("A test may erase only a virtual disk in a file.");
        }
        if (!Disks.InPe)
        {
            throw new InvalidOperationException("Windows is installed only from the boot media.");
        }
        if ((old ?? start.Disk) is not { } wanted)
        {
            throw new InvalidOperationException("The server did not say which disk to erase.");
        }
        var found = all.FirstOrDefault(d => d.Number == wanted);
        return InstallPlan.Problem(wanted, old is null ? start.DiskSize : null, start.Room, found?.Bus, found?.Size ?? 0) is { } problem ? throw new InvalidOperationException(problem) : wanted;
    }

    // The image can be downloaded, tried before anything is erased.
    private async Task Reachable(InstallStart start, CancellationToken stop)
    {
        using var answer = await Ask(0, Math.Min(start.Size, 1 << 20) - 1, stop).ConfigureAwait(false);
        var first = await answer.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        if (first.Length != Math.Min(start.Size, 1 << 20))
        {
            throw new InvalidOperationException("The image could not be downloaded.");
        }
    }

    private void Erase(int disk, (char System, char Windows, char Recovery) at)
    {
        var script = Path.Combine(Path.GetTempPath(), "disk.txt");
        File.WriteAllText(script, InstallPlan.DiskPart(disk, Disks.Uefi, at));
        var last = "";
        if (DiskCapture.Tool("diskpart.exe", $"/s \"{script}\"", line => last = line.Trim().Length > 0 ? line.Trim() : last) != 0 || !Directory.Exists(at.Windows + @":\") || !Directory.Exists(at.System + @":\"))
        {
            throw new InvalidOperationException($"The disk could not be partitioned: {last}");
        }
    }

    // Asks for the image from one byte to another.
    private async Task<HttpResponseMessage> Ask(long from, long? to, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, server + "/api/imaging/start/install/image");
        request.Headers.Add("X-Install", token);
        request.Headers.Range = new RangeHeaderValue(from, to);
        var answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
        if (answer.StatusCode == HttpStatusCode.PartialContent && answer.Content.Headers.ContentRange?.From == from)
        {
            return answer;
        }
        var code = answer.StatusCode;
        answer.Dispose();
        throw code == HttpStatusCode.NotFound ? new InvalidOperationException("The image is not on the server any more, or this was stopped in Rabbid Lab.") : new HttpRequestException($"{media.Name} answered {(int) code}.");
    }

    // The image onto the new partition, checked as it comes. A dropped connection goes on from what arrived.
    private async Task Download(InstallStart start, string image, string title, Action<Say> show, CancellationToken stop)
    {
        using var file = File.Create(image);
        using var sha = SHA256.Create();
        var buffer = new byte[1 << 20];
        var (at, misses, told) = (0L, 0, DateTime.MinValue);
        while (at < start.Size)
        {
            try
            {
                using var answer = await Ask(at, null, stop).ConfigureAwait(false);
                using var body = await answer.Content.ReadAsStreamAsync().ConfigureAwait(false);
                while (at < start.Size)
                {
                    var reading = body.ReadAsync(buffer, 0, (int) Math.Min(buffer.Length, start.Size - at), stop);
                    if (await Task.WhenAny(reading, Task.Delay(60000, stop)).ConfigureAwait(false) != reading)
                    {
                        _ = reading.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                        throw new HttpRequestException($"{media.Name} stopped sending.");
                    }
                    if (await reading.ConfigureAwait(false) is not (> 0 and var read))
                    {
                        break;
                    }
                    await file.WriteAsync(buffer, 0, read, stop).ConfigureAwait(false);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    (at, misses) = (at + read, 0);
                    var percent = (int) (at * 100 / start.Size);
                    show(new Say(title, $"Downloading the image {start.Image}: {percent}% of {start.Size / 1073741824.0:0.0} GB."));
                    if (DateTime.UtcNow - told > TimeSpan.FromSeconds(10))
                    {
                        told = DateTime.UtcNow;
                        await Tell(new InstallSay { Token = token, State = "downloading", Percent = percent }, "say", stop).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception e) when ((e is HttpRequestException or TaskCanceledException or WebException || (e is IOException && file.CanWrite && Room(image) > 0)) && !stop.IsCancellationRequested)
            {
                if (++misses > 60)
                {
                    throw new InvalidOperationException($"{media.Name} could not be reached for ten minutes.");
                }
                await Task.Delay(misses < 3 ? 1000 : 10000, stop).ConfigureAwait(false);
            }
        }
        sha.TransformFinalBlock(buffer, 0, 0);
        if (!string.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), start.Hash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The image did not download correctly.");
        }
    }

    // A full disk is not a dropped connection.
    private static long Room(string path) => new DriveInfo(path.Substring(0, 1)).AvailableFreeSpace;

    private async Task Apply(InstallStart start, string image, string windows, string title, Action<Say> show, CancellationToken stop)
    {
        var (at, told, last) = (0, DateTime.MinValue, "");
        var work = Task.Run(() => DiskCapture.Tool("dism.exe", $"/English /Apply-Image /ImageFile:\"{image}\" /Index:1 /ApplyDir:{windows} /ScratchDir:{windows}", line =>
        {
            if (Regex.Match(line, @"(\d+)(\.\d+)?%") is { Success: true } p)
            {
                at = int.Parse(p.Groups[1].Value);
            }
            else if (line.Trim().Length > 0)
            {
                last = line.Trim();
            }
        }), stop);
        while (!work.IsCompleted)
        {
            show(new Say(title, $"Applying the image {start.Image}: {at}%."));
            if (DateTime.UtcNow - told > TimeSpan.FromSeconds(10))
            {
                told = DateTime.UtcNow;
                await Tell(new InstallSay { Token = token, State = "applying", Percent = at }, "say", stop).ConfigureAwait(false);
            }
            await Task.WhenAny(work, Task.Delay(1000, stop)).ConfigureAwait(false);
        }
        if (await work.ConfigureAwait(false) != 0)
        {
            throw new InvalidOperationException($"DISM could not apply the image: {last}");
        }
    }

    // What the computer starts from, and its recovery environment.
    private static void Boot(string windows, char system, char recovery)
    {
        var last = "";
        void Line(string line) => last = line.Trim().Length > 0 ? line.Trim() : last;
        var tools = Path.Combine(windows, @"Windows\System32");
        var arguments = $"{windows}Windows /s {system}: /f {(Disks.Uefi ? "UEFI" : "BIOS")}";
        if (Disks.Uefi && Disks.Needs2023())
        {
            // The image's own bcdboot may be from before /bootex; Windows PE's is not.
            if (DiskCapture.Tool("bcdboot.exe", arguments + " /bootex", Line) != 0)
            {
                throw new InvalidOperationException($"This computer starts only what is signed with Microsoft's 2023 certificate, and the Windows in the image has no boot files signed with it. Update Windows on the reference computer and capture the image again. bcdboot: {last}");
            }
        }
        else if (DiskCapture.Tool(Path.Combine(tools, "bcdboot.exe"), arguments, Line) != 0)
        {
            throw new InvalidOperationException($"The boot files could not be written: {last}");
        }
        // Windows starts without a recovery environment too, so a failure here stops nothing.
        var from = Path.Combine(tools, @"Recovery\Winre.wim");
        if (File.Exists(from))
        {
            try
            {
                var to = Directory.CreateDirectory(recovery + @":\Recovery\WindowsRE").FullName;
                File.SetAttributes(from, FileAttributes.Normal);
                File.Copy(from, Path.Combine(to, "Winre.wim"), overwrite: true);
                DiskCapture.Tool(Path.Combine(tools, "reagentc.exe"), $"/setreimage /path {to} /target {windows}Windows", _ => { });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Left in the Windows folder.
            }
        }
    }

    // The computer's name, and for the client in the image: its server, and the token it joins with instead of waiting for approval.
    private void Prepare(InstallStart start, string windows)
    {
        if (!File.Exists(Path.Combine(windows, @"Program Files\Rabbid Lab Client\RabbidLab-Client.exe")))
        {
            throw new InvalidOperationException("The image has no Rabbid Lab client in it, so this computer cannot connect. Capture the image from a computer with the client.");
        }
        var panther = Directory.CreateDirectory(Path.Combine(windows, @"Windows\Panther\Unattend")).FullName;
        File.WriteAllText(Path.Combine(panther, "Unattend.xml"), InstallPlan.Unattend(start.Computer), new UTF8Encoding(false));
        const string hive = "RabbidLabImage";
        if (DiskCapture.Tool("reg.exe", $"load HKLM\\{hive} \"{Path.Combine(windows, @"Windows\System32\config\SOFTWARE")}\"", _ => { }) != 0)
        {
            throw new InvalidOperationException("The registry of the new Windows could not be opened.");
        }
        try
        {
            var locked = new RegistrySecurity();
            locked.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            {
                locked.AddAccessRule(new RegistryAccessRule(new SecurityIdentifier(sid, null), RegistryRights.FullControl, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
            }
            using var client = Registry.LocalMachine.CreateSubKey($@"{hive}\Rabbid Lab\Client");
            client.SetValue("Server", server);
            client.SetValue("CertificateFingerprint", media.Key);
            client.DeleteSubKeyTree("Install", throwOnMissingSubKey: false);
            using var install = client.CreateSubKey("Install", RegistryKeyPermissionCheck.ReadWriteSubTree, locked);
            install.SetValue("Ticket", token);
        }
        finally
        {
            for (var i = 0; i < 10 && DiskCapture.Tool("reg.exe", $"unload HKLM\\{hive}", _ => { }) != 0; i++)
            {
                Thread.Sleep(500);
            }
        }
    }

    // How it goes, for the page. Whether the server got it.
    private async Task<bool> Tell(InstallSay say, string what, CancellationToken stop)
    {
        try
        {
            var (code, _) = await Link.Post<object>(http, $"{server}/api/imaging/start/install/{what}", say, stop).ConfigureAwait(false);
            return code is HttpStatusCode.OK or HttpStatusCode.NotFound;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    // With the old Windows still there, its next start is a normal one.
    private void Leave()
    {
        if (old is null || erased)
        {
            return;
        }
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            try
            {
                Directory.Delete(Path.Combine(drive.RootDirectory.FullName, FolderName), recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Not on this drive.
            }
        }
    }

    public void Dispose() => http.Dispose();
}
