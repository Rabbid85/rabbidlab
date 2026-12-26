using System;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;

namespace RabbidLab.Client;

/// <summary>One exe, several modes: --service (the RabbidLabClient service), --check-in (one round in a console, for testing, as admin), --join (save the server address, as admin), no args (tray icon). Anything else is an error.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 0 || (args.Length == 1 && args[0] == "--tray"))
        {
            // Quiet (Group Policy only): no tray icon at sign-in. Still shows when opened from the Start menu or reopened after an update (Tray.Kept).
            if (args.Length == 1 && Tray.Kept(take: false) is null && Settings.Read().Quiet)
            {
                return 0;
            }
            // One tray icon for each person signed in. Started with nothing (the Start menu), it opens its window too.
            using var one = new Mutex(true, @"Local\RabbidLab.Client.Tray", out var first);
            if (!first)
            {
                if (args.Length == 0)
                {
                    // The icon is there already: the Start menu shortcut has it open its window.
                    if (EventWaitHandle.TryOpenExisting(Tray.ShowSignal, out var show))
                    {
                        show.Set();
                        show.Dispose();
                    }
                    return 0;
                }
                // Another tray instance is running. It may be exiting after an update, so wait a few seconds for it.
                try
                {
                    if (!one.WaitOne(TimeSpan.FromSeconds(8)))
                    {
                        return 0;
                    }
                }
                catch (AbandonedMutexException)
                {
                    // It went without letting go: the place is this one's.
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Tray(open: args.Length == 0));
            return 0;
        }
        // Started by the service in a user's session (Screenshot.cs): capture one screen, then show the note.
        if (args.Length == 3 && args[0] == "--screenshot")
        {
            return Screenshot.Take(args[1], args[2]);
        }
        if (args.Length == 1 && args[0] == "--it-note")
        {
            return Screenshot.Tell();
        }
        if (args.Length == 1 && args[0] == "--service")
        {
            ServiceBase.Run(new ClientService());
            return 0;
        }
        if (args.Length == 1 && args[0] == "--guard")
        {
            // The second service, which keeps the first there and running (Keeper.cs).
            ServiceBase.Run(new GuardService());
            return 0;
        }
        if (args.Length is 1 or 2 && args[0] == Rollback.Argument)
        {
            // The kept copy of the client before an update, run by a Windows task (Rollback.cs).
            return Rollback.Run(trying: args.Length == 2 && args[1] == Rollback.Try);
        }
        if (args.Length == 3 && args[0] == "--join")
        {
            return new JoinLink { Server = args[1], Fingerprint = args[2] }.Run();
        }
        if (args.Length == 1 && args[0] == "--unlock")
        {
            // Uninstall, while it's locked: the uninstall code. The client's window starts this as an administrator.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new UnlockWindow());
            return 0;
        }
        if (args.Length == 1 && args[0] == "--unblock")
        {
            // Unblock as a local admin after a day without the server. The client window launches this elevated.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            return BlockedWindow.RunAsAdministrator();
        }
        if (args.Length == 1 && args[0] == "--check-in")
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
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException or UriFormatException)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }
        // Not one of the ways it runs: nothing is started.
        Console.Error.WriteLine("Usage: RabbidLab-Client [--tray | --service | --check-in | --unlock | --unblock | --join <server> <fingerprint>]");
        return 2;
    }
}
