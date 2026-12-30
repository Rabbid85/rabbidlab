using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RabbidLab.Imaging;

/// <summary>the full-screen window in Windows PE; the four switches are for testing</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length == 5 && args[0] == "--picture")
        {
            var size = args[4].Split('x').Select(int.Parse).ToArray();
            ScreenPainter.SavePicture(args[1], new Status(args[2], args[3].Split('|')), size[0], size[1]);
            return 0;
        }

        var media = Media.Read(AppDomain.CurrentDomain.BaseDirectory);
        if (args.Length == 2 && args[0] == "--once")
        {
            return ConnectOnce(media, args[1]);
        }

        if (args.Length == 3 && args[0] == "--send")
        {
            return SendImage(media, args[1], args[2]);
        }

        if (args.Length == 4 && args[0] == "--disk")
        {
            return InstallOnVirtualDisk(media, args[1], int.Parse(args[2]), args[3]);
        }

        Application.Run(new ImagingScreen(media));
        return 0;
    }

    private static int ConnectOnce(Media media, string resultFile)
    {
        using var list = new WaitingList(media, ThisComputer.Read());
        var status = list.Report().GetAwaiter().GetResult();
        return Save(resultFile, status, status.IsWaiting);
    }

    // an image that's already in the folder, as if this computer had captured it
    private static int SendImage(Media media, string root, string resultFile)
    {
        using var capture = DiskCapture.FindOn(media, root, isMade: true);
        if (capture is null)
        {
            return Save(resultFile, new Status("No capture there"), false);
        }

        var (status, isDone) = capture.Run(_ => { }).GetAwaiter().GetResult();
        return Save(resultFile, status, isDone);
    }

    private static int InstallOnVirtualDisk(Media media, string token, int disk, string resultFile)
    {
        using var install = new DiskInstall(media, token, testDisk: disk);
        var (status, isInstalled) = install.Run(_ => { }).GetAwaiter().GetResult();
        return Save(resultFile, status, isInstalled);
    }

    private static int Save(string file, Status status, bool isGood)
    {
        File.WriteAllText(file, status.Title + "\r\n" + string.Join("\r\n", status.Lines));
        return isGood ? 0 : 1;
    }
}
