using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RabbidLab.Imaging;

/// <summary>No arguments: the full-screen window in Windows PE. --picture draws one of its screens to a PNG, --once connects once and says how it went, --send sends a WIM that is already in a folder as a capture, and --disk installs on a virtual disk in a file with a token; all four are for testing.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetCompatibleTextRenderingDefault(false);
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        if (args.Length == 5 && args[0] == "--picture")
        {
            Screen.Picture(args[1], new Say(args[2], args[3].Split('|')), args[4]);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--once")
        {
            using var link = new Link(Media.Read(folder), ThisComputer.Read());
            var said = link.Round(CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllText(args[1], said.Title + "\r\n" + string.Join("\r\n", said.Lines));
            return said.Waiting ? 0 : 1;
        }
        if (args.Length == 3 && args[0] == "--send")
        {
            using var capture = DiskCapture.At(Media.Read(folder), args[1], made: true);
            var (end, done) = capture is null ? (new Say("No capture there"), false) : capture.Run(_ => { }, CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllText(args[2], end.Title + "\r\n" + string.Join("\r\n", end.Lines));
            return done ? 0 : 1;
        }
        if (args.Length == 4 && args[0] == "--disk")
        {
            using var install = new DiskInstall(Media.Read(folder), args[1], test: int.Parse(args[2]));
            var (end, done) = install.Run(_ => { }, CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllText(args[3], end.Title + "\r\n" + string.Join("\r\n", end.Lines));
            return done ? 0 : 1;
        }
        Application.Run(new Screen(Media.Read(folder)));
        return 0;
    }
}
