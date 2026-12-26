using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>What the image's job on the reference computer left for Windows PE (Images.cs on the server), and what is sent about it.</summary>
[DataContract]
internal sealed class CaptureSay
{
    [DataMember(Name = "token")] public string Token { get; set; } = "";
    [DataMember(Name = "state", EmitDefaultValue = false)] public string? State { get; set; }
    [DataMember(Name = "percent", EmitDefaultValue = false)] public int? Percent { get; set; }
    [DataMember(Name = "size", EmitDefaultValue = false)] public long? Size { get; set; }
    [DataMember(Name = "hash", EmitDefaultValue = false)] public string? Hash { get; set; }
    [DataMember(Name = "why", EmitDefaultValue = false)] public string? Why { get; set; }
}

[DataContract]
internal sealed class CaptureStart
{
    [DataMember(Name = "name")] public string Name { get; set; } = "";
    [DataMember(Name = "at")] public long At { get; set; }
    [DataMember(Name = "piece")] public int Piece { get; set; }
}

/// <summary>Captures the reference computer's Windows into a WIM on its own drive, sends it to the server in pieces, and removes what it left.</summary>
internal sealed class DiskCapture : IDisposable
{
    public const string FolderName = "RabbidLabCapture";

    // What an image doesn't need, and this computer's own client identity: each computer made from the image joins as itself.
    private const string Leave = """
        [ExclusionList]
        \$ntfs.log
        \hiberfil.sys
        \pagefile.sys
        \swapfile.sys
        \System Volume Information
        \$Recycle.Bin
        \RECYCLER
        \Windows\CSC
        \RabbidLabCapture
        \ProgramData\Rabbid Lab Client

        [CompressionExclusionList]
        *.mp3
        *.zip
        *.cab
        \WINDOWS\inf\*.pnf
        """;

    private readonly Media media;
    private readonly string root; // the Windows drive, such as C:\
    private readonly string token;
    private readonly HttpClient http;
    private readonly bool made; // testing: the WIM is already there, and nothing on this computer is read or changed
    private string server = "";
    private string name = "";

    private DiskCapture(Media media, string root, string token, bool made)
    {
        (this.media, this.root, this.token, this.made) = (media, root, token, made);
        http = Link.Client(media, _ => { }, TimeSpan.FromMinutes(5));
    }

    private string Folder => Path.Combine(root, FolderName);
    private string Wim => Path.Combine(Folder, "image.wim");

    /// <summary>The capture waiting on one of this computer's drives, when there is one.</summary>
    public static DiskCapture? Find(Media media) => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => At(media, d.RootDirectory.FullName, false)).FirstOrDefault(c => c is not null);

    public static DiskCapture? At(Media media, string root, bool made)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(root, FolderName, "capture.json"));
            return new DiskCapture(media, root, ((CaptureSay) new DataContractJsonSerializer(typeof(CaptureSay)).ReadObject(file)).Token, made);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            return null;
        }
    }

    /// <summary>All of it. show is told what is happening. The last thing to show, and whether the image is on the server.</summary>
    public async Task<(Say Say, bool Done)> Run(Action<Say> show, CancellationToken stop)
    {
        try
        {
            if (await Begin(show, stop).ConfigureAwait(false) is not { } start)
            {
                Clear();
                return (new Say("This capture was stopped", "It was removed in Rabbid Lab, or it took more than a day.", After), false);
            }
            name = start.Name;
            if (!made)
            {
                Forget();
                await Take(show, stop).ConfigureAwait(false);
            }
            show(new Say($"Checking the image {name}", "This takes a few minutes."));
            var size = new FileInfo(Wim).Length;
            string hash;
            using (var sha = SHA256.Create())
            using (var read = File.OpenRead(Wim))
            {
                hash = BitConverter.ToString(sha.ComputeHash(read)).Replace("-", "");
            }
            await Send(start, size, show, stop).ConfigureAwait(false);
            show(new Say($"{media.Name} is checking the image {name}", "This takes a few minutes."));
            using (var slow = Link.Client(media, _ => { }, TimeSpan.FromHours(1)))
            {
                var (code, _) = await Link.Post<object>(slow, server + "/api/imaging/start/capture/done", new CaptureSay { Token = token, Size = size, Hash = hash }, stop).ConfigureAwait(false);
                if (code != HttpStatusCode.OK)
                {
                    throw new InvalidOperationException("The image did not arrive correctly.");
                }
            }
            Clear();
            return (new Say($"The image {name} is captured", $"It is in Rabbid Lab, under Imaging, Images. This computer turns off now.", After), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.ComponentModel.Win32Exception)
        {
            await Tell(new CaptureSay { Token = token, Why = e.Message }, "failed", stop).ConfigureAwait(false);
            Clear();
            return (new Say("The image was not captured", e.Message, After), false);
        }
    }

    private const string After = "Its Windows was reset by Sysprep: its next start asks to set it up again.";

    // Finds the server and asks which image this is. Null when the server doesn't know it any more.
    private async Task<CaptureStart?> Begin(Action<Say> show, CancellationToken stop)
    {
        while (true)
        {
            foreach (var address in media.Servers)
            {
                try
                {
                    var (code, start) = await Link.Post<CaptureStart>(http, address + "/api/imaging/start/capture/begin", new CaptureSay { Token = token }, stop).ConfigureAwait(false);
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
            show(new Say($"Looking for {media.Name}", "It has not answered yet. Check that this computer is on a network that can reach the server."));
            await Task.Delay(5000, stop).ConfigureAwait(false);
        }
    }

    // The client's record of its server stays, so a computer made from the image connects to it; what belongs to this one computer goes.
    private void Forget()
    {
        const string hive = @"HKLM\RabbidLabImage";
        if (Tool("reg.exe", $"load {hive} \"{Path.Combine(root, @"Windows\System32\config\SOFTWARE")}\"", _ => { }) != 0)
        {
            throw new InvalidOperationException("The registry of the reference computer could not be opened.");
        }
        foreach (var value in new[] { "LastContact", "UninstallCode", "UnlockAfterDays", "CodeUnlockedUntil", "CodeUsed", "RemovalUntil" })
        {
            Tool("reg.exe", $@"delete ""{hive}\Rabbid Lab\Client"" /v {value} /f", _ => { });
        }
        Tool("reg.exe", $@"delete ""{hive}\Rabbid Lab\Client\Install"" /f", _ => { });
        Tool("reg.exe", $"unload {hive}", _ => { });
    }

    private async Task Take(Action<Say> show, CancellationToken stop)
    {
        var list = Path.Combine(Folder, "leave.ini");
        File.WriteAllText(list, Leave.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        File.Delete(Wim);
        var last = "";
        var (at, told) = (0, DateTime.MinValue);
        show(new Say($"Capturing the image {name}", "Reading this computer's drive."));
        var work = Task.Run(() => Tool("dism.exe", $"/English /Capture-Image /ImageFile:\"{Wim}\" /CaptureDir:{root} /Name:\"{name.Replace("\"", "")}\" /ConfigFile:\"{list}\" /ScratchDir:\"{Folder}\" /Compress:fast", line =>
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
            show(new Say($"Capturing the image {name}", $"Reading this computer's drive: {at}%."));
            if (DateTime.UtcNow - told > TimeSpan.FromSeconds(15))
            {
                told = DateTime.UtcNow;
                await Tell(new CaptureSay { Token = token, State = "capturing", Percent = at }, "say", stop).ConfigureAwait(false);
            }
            await Task.WhenAny(work, Task.Delay(1000, stop)).ConfigureAwait(false);
        }
        if (await work.ConfigureAwait(false) != 0)
        {
            throw new InvalidOperationException($"DISM could not capture the drive: {last}");
        }
    }

    // One piece after another, each where the server says it goes. A dropped connection goes on from what arrived.
    private async Task Send(CaptureStart start, long size, Action<Say> show, CancellationToken stop)
    {
        using var file = File.OpenRead(Wim);
        var (at, misses, told) = (start.At, 0, DateTime.MinValue);
        var buffer = new byte[Math.Max(1 << 16, Math.Min(start.Piece, 1 << 26))];
        while (at < size)
        {
            var percent = (int) (at * 100 / size);
            show(new Say($"Sending the image {name}", $"To {media.Name}: {percent}% of {size / 1073741824.0:0.0} GB."));
            if (DateTime.UtcNow - told > TimeSpan.FromSeconds(10))
            {
                told = DateTime.UtcNow;
                await Tell(new CaptureSay { Token = token, State = "uploading", Percent = percent }, "say", stop).ConfigureAwait(false);
            }
            file.Position = at;
            var read = file.Read(buffer, 0, buffer.Length);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{server}/api/imaging/start/capture/piece?at={at}") { Content = new ByteArrayContent(buffer, 0, read) };
                request.Headers.Add("X-Capture", token);
                using var answer = await http.SendAsync(request, stop).ConfigureAwait(false);
                if (answer.StatusCode is HttpStatusCode.NotFound or (HttpStatusCode) 507)
                {
                    throw new InvalidOperationException(answer.StatusCode == HttpStatusCode.NotFound ? "The capture was removed in Rabbid Lab." : $"{media.Name} could not save the image. Its drive may be full.");
                }
                if (answer.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Conflict))
                {
                    throw new HttpRequestException($"{media.Name} answered {(int) answer.StatusCode}.");
                }
                var was = at;
                using var body = await answer.Content.ReadAsStreamAsync().ConfigureAwait(false);
                at = ((CaptureStart) new DataContractJsonSerializer(typeof(CaptureStart)).ReadObject(body)).At;
                if (at > was)
                {
                    misses = 0;
                    continue;
                }
                misses++;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or SerializationException && !stop.IsCancellationRequested)
            {
                if (++misses > 60)
                {
                    throw new InvalidOperationException($"{media.Name} could not be reached for ten minutes.");
                }
            }
            await Task.Delay(misses < 3 ? 1000 : 10000, stop).ConfigureAwait(false);
        }
    }

    // How it goes, for the page. Missing one is no reason to stop.
    private async Task Tell(CaptureSay say, string what, CancellationToken stop)
    {
        try
        {
            await Link.Post<object>(http, $"{server}/api/imaging/start/capture/{what}", say, stop).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            // The next one tells.
        }
    }

    private void Clear()
    {
        try
        {
            if (!made)
            {
                Directory.Delete(Folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It stays on the reference computer, and is not in the image.
        }
    }

    /// <summary>Runs one of Windows PE's own programs, with each line it writes. Its exit code.</summary>
    public static int Tool(string program, string arguments, Action<string> line)
    {
        using var p = new Process { StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        p.OutputDataReceived += (_, e) => { if (e.Data is { } said) { line(said); } };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { } said) { line(said); } };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.WaitForExit();
        return p.ExitCode;
    }

    public void Dispose() => http.Dispose();
}
