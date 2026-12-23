using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RabbidLab.Imaging;

/// <summary>No arguments: the full-screen window in Windows PE. --picture draws one of its screens to a PNG, and --once connects once and says how it went; both are for testing.</summary>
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
        Application.Run(new Screen(Media.Read(folder)));
        return 0;
    }
}
