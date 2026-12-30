using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security;
using System.Threading.Tasks;

namespace RabbidLab.Imaging;

/// <summary>installs an image on this computer; the server, the disk and the download are checked before anything is erased</summary>
internal sealed class DiskInstall : IDisposable
{
    private const string Folder = "RabbidLabImaging";
    private const string Unchanged = "Nothing on this computer was changed.";

    private readonly Media media;
    private readonly string token;
    private readonly HttpClient http;

    // the disk of the old Windows, when a job reimages this computer
    private readonly int? oldDisk;

    // a virtual disk in a file
    private readonly int? testDisk;

    private string server = "";
    private bool isErased;

    public DiskInstall(Media media, string token, int? oldDisk = null, int? testDisk = null)
    {
        this.media = media;
        this.token = token;
        this.oldDisk = oldDisk;
        this.testDisk = testDisk;
        http = ServerApi.MakeClient(media, TimeSpan.FromMinutes(1));
    }

    private bool HasOldWindows => oldDisk is not null && !isErased;

    /// <summary>the install a job left on one of this computer's drives</summary>
    public static DiskInstall? Find(Media media)
    {
        foreach (var drive in JobFolder.FindDrives())
        {
            var token = JobFolder.ReadToken(Path.Combine(drive, Folder, "install.json"));
            if (token is not null && Disks.FindDiskOf(drive[0]) is { } disk)
            {
                return new DiskInstall(media, token, disk);
            }
        }

        return null;
    }

    /// <summary>the last thing to show, and whether to restart: into the new Windows, or the old one when nothing was changed</summary>
    public async Task<(Status Status, bool MustRestart)> Run(Action<Status> show)
    {
        try
        {
            var order = await FindOrder(show);
            if (order is null)
            {
                RemoveJob();
                var title = server.Length == 0 ? $"{media.Name} did not answer" : "This was stopped in Rabbid Lab";
                return (new Status(title, Unchanged), HasOldWindows);
            }

            var disk = ChooseDisk(order);
            await Install(order, disk, show);
            var status = new Status(
                $"Windows is installed on {order.Computer}",
                "Remove the boot media now. This computer restarts by itself.",
                $"{order.Setup} goes on in Rabbid Lab once Windows has started.");
            return (status, true);
        }
        catch (Exception e) when (IsExpected(e))
        {
            var why = isErased ? e.Message : $"{e.Message} Nothing was changed.";
            await TellUntilHeard("failed", new InstallReport { Token = token, Why = why });
            RemoveJob();
            return (new Status("Windows was not installed", why), HasOldWindows);
        }
    }

    public void Dispose() => http.Dispose();

    private static bool IsExpected(Exception e) =>
        e is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or HttpRequestException
            or TaskCanceledException
            or SecurityException
            or Win32Exception;

    // null when the server doesn't know it any more, or never answered and there's an old Windows to go back to
    private async Task<InstallOrder?> FindOrder(Action<Status> show)
    {
        var until = DateTime.UtcNow.AddMinutes(20);
        while (oldDisk is null || DateTime.UtcNow < until)
        {
            var form = new InstallReport { Token = token };
            var (address, order) = await ServerApi.Find<InstallOrder>(http, media, "/api/imaging/start/install/begin", form);
            if (address is not null)
            {
                server = address;
                return order;
            }

            show(new Status(
                $"Looking for {media.Name}",
                "It has not answered yet. Check that this computer is on a network that can reach the server.",
                Unchanged));
            await Task.Delay(5000);
        }

        return null;
    }

    // throws unless it's surely the disk that was meant
    private int ChooseDisk(InstallOrder order)
    {
        var disks = Disks.ReadAll();
        if (testDisk is not null)
        {
            return disks.Any(disk => disk.Number == testDisk && disk.Bus == InstallPlan.FileDisk)
                ? testDisk.Value
                : throw new InvalidOperationException("A test may erase only a virtual disk in a file.");
        }

        if (!Firmware.IsWindowsPe())
        {
            throw new InvalidOperationException("Windows is installed only from the boot media.");
        }

        var number = oldDisk ?? order.Disk ?? throw new InvalidOperationException("The server did not say which disk to erase.");
        var found = disks.Find(disk => disk.Number == number);
        var approvedSize = oldDisk is null ? order.DiskSize : null;
        var problem = InstallPlan.Problem(number, approvedSize, order.Room, found?.Bus, found?.Size ?? 0);
        return problem is null ? number : throw new InvalidOperationException(problem);
    }

    private async Task Install(InstallOrder order, int disk, Action<Status> show)
    {
        var download = new ImageDownload(http, media.Name, server, token, order);
        await download.CheckReachable();

        var letters = InstallPlan.Letters(DriveInfo.GetDrives().Select(drive => drive.Name[0]));
        var title = $"Installing Windows on {order.Computer}";
        show(new Status(title, "Erasing the disk."));
        await Tell("say", new InstallReport { Token = token, State = "erasing" });
        isErased = true;
        Erase(disk, letters);

        var root = letters.Windows + @":\";
        var image = Path.Combine(root, "RabbidLabImage.wim");
        var downloading = Report(show, "downloading");
        await download.Save(image, percent => downloading.Say(
            new Status(title, $"Downloading the image {order.Image}: {percent}% of {order.Size / 1073741824.0:0.0} GB."),
            percent));

        var applying = Report(show, "applying");
        var dism = new WindowsTool(
            "dism.exe",
            $"/English /Apply-Image /ImageFile:\"{image}\" /Index:1 /ApplyDir:{root} /ScratchDir:{root}");
        var isApplied = await dism.RunWithProgress(percent => applying.Say(
            new Status(title, $"Applying the image {order.Image}: {percent}%."),
            percent));
        if (!isApplied)
        {
            throw new InvalidOperationException($"DISM could not apply the image: {dism.LastLine}");
        }

        File.Delete(image);

        show(new Status(title, "Getting it ready for its first start."));
        var windows = new NewWindows(letters.System, letters.Windows, letters.Recovery);
        windows.WriteBootFiles();
        windows.MoveRecovery();
        windows.CheckForClient();
        windows.SetName(order.Computer);
        windows.ConnectClient(server, media.Key, token);
        await TellUntilHeard("say", new InstallReport { Token = token, State = "starting", Percent = 100 });
    }

    private static void Erase(int disk, (char System, char Windows, char Recovery) letters)
    {
        var script = Path.Combine(Path.GetTempPath(), "disk.txt");
        File.WriteAllText(script, InstallPlan.DiskPart(disk, Firmware.IsUefi(), letters));
        var diskPart = new WindowsTool("diskpart.exe", $"/s \"{script}\"");
        if (!diskPart.Run() || !Directory.Exists(letters.Windows + @":\") || !Directory.Exists(letters.System + @":\"))
        {
            throw new InvalidOperationException($"The disk could not be partitioned: {diskPart.LastLine}");
        }
    }

    private ProgressReport Report(Action<Status> show, string state) => new(
        TimeSpan.FromSeconds(10),
        show,
        percent => Tell("say", new InstallReport { Token = token, State = state, Percent = percent }));

    // false when the server didn't get it
    private async Task<bool> Tell(string what, InstallReport report)
    {
        try
        {
            var code = await ServerApi.Send(http, $"{server}/api/imaging/start/install/{what}", report);
            return code is HttpStatusCode.OK or HttpStatusCode.NotFound;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task TellUntilHeard(string what, InstallReport report)
    {
        for (var tries = 0; tries < 10; tries++)
        {
            if (await Tell(what, report))
            {
                return;
            }

            await Task.Delay(3000);
        }
    }

    // so the next start of the old Windows is a normal one
    private void RemoveJob()
    {
        if (!HasOldWindows)
        {
            return;
        }

        foreach (var drive in JobFolder.FindDrives())
        {
            JobFolder.Delete(Path.Combine(drive, Folder));
        }
    }
}
