using System;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>one program that runs as the tray icon, the services, or one of a few short tasks</summary>
internal static class Program
{
    private const string Usage =
        "Usage: RabbidLab-Client [--tray | --service | --check-in | --unlock | --unblock | --join <server> <fingerprint>]";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            return ShowTray(isFromStartMenu: true);
        }

        if (args[0] == Rollback.Argument && args.Length <= 2)
        {
            return Rollback.Run(trying: args.Length == 2 && args[1] == Rollback.Try);
        }

        if (args.Length == 1)
        {
            return RunMode(args[0]);
        }

        if (args.Length == 3 && args[0] == "--screenshot")
        {
            return Screenshot.Take(args[1], args[2]);
        }

        if (args.Length == 3 && args[0] == "--join")
        {
            return new JoinLink { Server = args[1], Fingerprint = args[2] }.Run();
        }

        return ShowUsage();
    }

    private static int RunMode(string mode)
    {
        switch (mode)
        {
            case "--tray":
                return ShowTray(isFromStartMenu: false);
            case "--service":
                ServiceBase.Run(new ClientService());
                return 0;
            case "--guard":
                ServiceBase.Run(new GuardService());
                return 0;
            case "--it-note":
                return Screenshot.Tell();
            case "--unlock":
                PrepareWindows();
                Application.Run(new UnlockWindow());
                return 0;
            case "--unblock":
                PrepareWindows();
                return BlockedWindow.RunAsAdministrator();
            case "--check-in":
                return CheckIn();
            case Leaving.Argument:
                return Leaving.Run();
            default:
                return ShowUsage();
        }
    }

    private static int ShowUsage()
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }

    private static void PrepareWindows()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
    }

    // one icon for each person signed in. The Start menu opens the window too
    private static int ShowTray(bool isFromStartMenu)
    {
        // Quiet only hides the icon at sign-in, not after an update took it away
        if (!isFromStartMenu && Tray.Kept(take: false) is null && Settings.Read().Quiet)
        {
            return 0;
        }

        using var only = new Mutex(true, @"Local\RabbidLab.Client.Tray", out var isFirst);
        if (!isFirst && isFromStartMenu)
        {
            OpenRunningWindow();
            return 0;
        }

        if (!isFirst && !IsTurn(only))
        {
            return 0;
        }

        PrepareWindows();
        Application.Run(new Tray(open: isFromStartMenu));
        return 0;
    }

    private static void OpenRunningWindow()
    {
        if (EventWaitHandle.TryOpenExisting(Tray.ShowSignal, out var show))
        {
            show.Set();
            show.Dispose();
        }
    }

    // the one that's there could be on its way out for an update
    private static bool IsTurn(Mutex only)
    {
        try
        {
            return only.WaitOne(TimeSpan.FromSeconds(8));
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    // one check-in in a console, for an administrator who wants to see how it goes
    private static int CheckIn()
    {
        try
        {
            if (!Folder.Secure())
            {
                Console.Error.WriteLine($"{Folder.Data} was made by another account and cannot be moved aside. Delete or rename it, then try again.");
                return 1;
            }

            var status = new Agent().Round(CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine(status.Describe());
            return status.State is Status.Connected or Status.Waiting ? 0 : 1;
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is ArgumentException or UriFormatException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
