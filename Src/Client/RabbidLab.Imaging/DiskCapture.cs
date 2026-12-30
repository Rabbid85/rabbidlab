using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>captures the reference computer's Windows on its own drive, sends it to the server and removes what it left</summary>
internal sealed class DiskCapture : IDisposable
{
    private const string FolderName = "RabbidLabCapture";
    private const string AfterSysprep = "Its Windows was reset by Sysprep: its next start asks to set it up again.";

    // the client's folder has this computer's own identity in it, a computer made from the image joins as itself
    private const string Exclusions = """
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

    // of the client on this one computer; the server and its key stay, so a computer made from the image connects to it
    private static readonly string[] OwnValues =
    [
        "LastContact",
        "UninstallCode",
        "UnlockAfterDays",
        "CodeUnlockedUntil",
        "CodeUsed",
        "RemovalUntil",
    ];

    private readonly Media media;
    private readonly HttpClient http;

    // the Windows drive, such as C:\
    private readonly string root;
    private readonly string token;
    private readonly string folder;
    private readonly string image;

    // a test: the image is already there, and nothing on this computer is read or changed
    private readonly bool isMade;

    private string server = "";
    private string name = "";

    private DiskCapture(Media media, string root, string token, bool isMade)
    {
        this.media = media;
        this.root = root;
        this.token = token;
        this.isMade = isMade;
        folder = Path.Combine(root, FolderName);
        image = Path.Combine(folder, "image.wim");
        http = ServerApi.MakeClient(media, TimeSpan.FromMinutes(5));
    }

    /// <summary>the capture that waits on one of this computer's drives</summary>
    public static DiskCapture? Find(Media media) =>
        JobFolder.FindDrives().Select(root => FindOn(media, root)).FirstOrDefault(capture => capture is not null);

    public static DiskCapture? FindOn(Media media, string root, bool isMade = false)
    {
        var token = JobFolder.ReadToken(Path.Combine(root, FolderName, "capture.json"));
        return token is null ? null : new DiskCapture(media, root, token, isMade);
    }

    /// <summary>the last thing to show, and whether the image is on the server</summary>
    public async Task<(Status Status, bool IsDone)> Run(Action<Status> show)
    {
        try
        {
            var order = await FindOrder(show);
            if (order is null)
            {
                Clear();
                var stopped = new Status("This capture was stopped", "It was removed in Rabbid Lab, or it took more than a day.", AfterSysprep);
                return (stopped, false);
            }

            name = order.Name;
            if (!isMade)
            {
                ForgetComputer();
                await Capture(show);
            }

            await Send(order, show);
            Clear();
            var captured = new Status(
                $"The image {name} is captured",
                "It is in Rabbid Lab, under Imaging, Images. This computer turns off now.",
                AfterSysprep);
            return (captured, true);
        }
        catch (Exception e) when (IsExpected(e))
        {
            await Tell("failed", new CaptureReport { Token = token, Why = e.Message });
            Clear();
            return (new Status("The image was not captured", e.Message, AfterSysprep), false);
        }
    }

    public void Dispose() => http.Dispose();

    private static bool IsExpected(Exception e) =>
        e is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or HttpRequestException
            or TaskCanceledException
            or Win32Exception;

    // null when the server doesn't know it any more
    private async Task<CaptureOrder?> FindOrder(Action<Status> show)
    {
        while (true)
        {
            var form = new CaptureReport { Token = token };
            var (address, order) = await ServerApi.Find<CaptureOrder>(http, media, "/api/imaging/start/capture/begin", form);
            if (address is not null)
            {
                server = address;
                return order;
            }

            show(new Status(
                $"Looking for {media.Name}",
                "It has not answered yet. Check that this computer is on a network that can reach the server."));
            await Task.Delay(5000);
        }
    }

    private void ForgetComputer()
    {
        using var hive = SoftwareHive.Load(root)
            ?? throw new InvalidOperationException("The registry of the reference computer could not be opened.");
        const string Client = $@"HKLM\{SoftwareHive.Name}\Rabbid Lab\Client";
        foreach (var value in OwnValues)
        {
            new WindowsTool("reg.exe", $@"delete ""{Client}"" /v {value} /f").Run();
        }

        new WindowsTool("reg.exe", $@"delete ""{Client}\Install"" /f").Run();
    }

    private async Task Capture(Action<Status> show)
    {
        var exclusions = Path.Combine(folder, "leave.ini");
        File.WriteAllText(exclusions, Exclusions.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        File.Delete(image);
        show(new Status($"Capturing the image {name}", "Reading this computer's drive."));

        // a backslash at the end would escape the quote after it
        var quoted = Regex.Replace(name.Replace("\"", ""), @"(\\+)$", "$1$1");
        string[] arguments =
        [
            "/English",
            "/Capture-Image",
            $"/ImageFile:\"{image}\"",
            $"/CaptureDir:{root}",
            $"/Name:\"{quoted}\"",
            $"/ConfigFile:\"{exclusions}\"",
            $"/ScratchDir:\"{folder}\"",
            "/Compress:fast",
        ];
        var dism = new WindowsTool("dism.exe", string.Join(" ", arguments));
        var capturing = Report(show, "capturing", TimeSpan.FromSeconds(15));
        var isDone = await dism.RunWithProgress(percent => capturing.Say(
            new Status($"Capturing the image {name}", $"Reading this computer's drive: {percent}%."),
            percent));
        if (!isDone)
        {
            throw new InvalidOperationException($"DISM could not capture the drive: {dism.LastLine}");
        }
    }

    private async Task Send(CaptureOrder order, Action<Status> show)
    {
        show(new Status($"Checking the image {name}", "This takes a few minutes."));
        var size = new FileInfo(image).Length;
        var hash = Hash(image);

        var uploading = Report(show, "uploading", TimeSpan.FromSeconds(10));
        await new ImageUpload(http, media.Name, server, token).Send(image, order, percent => uploading.Say(
            new Status($"Sending the image {name}", $"To {media.Name}: {percent}% of {size / 1073741824.0:0.0} GB."),
            percent));

        // the server reads all of it before it answers
        show(new Status($"{media.Name} is checking the image {name}", "This takes a few minutes."));
        using var patient = ServerApi.MakeClient(media, TimeSpan.FromHours(1));
        var form = new CaptureReport
        {
            Token = token,
            Size = size,
            Hash = hash,
        };
        if (await ServerApi.Send(patient, server + "/api/imaging/start/capture/done", form) != HttpStatusCode.OK)
        {
            throw new InvalidOperationException("The image did not arrive correctly.");
        }
    }

    private static string Hash(string path)
    {
        using var sha = SHA256.Create();
        using var file = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
    }

    private ProgressReport Report(Action<Status> show, string state, TimeSpan interval) => new(
        interval,
        show,
        percent => Tell("say", new CaptureReport { Token = token, State = state, Percent = percent }));

    private async Task Tell(string what, CaptureReport report)
    {
        try
        {
            await ServerApi.Send(http, $"{server}/api/imaging/start/capture/{what}", report);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            // the next one tells
        }
    }

    private void Clear()
    {
        if (!isMade)
        {
            JobFolder.Delete(folder);
        }
    }
}
