using System;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>the RabbidLabClient service: it checks in with the server, and keeps everything else in the client running</summary>
internal sealed class ClientService : ServiceBase
{
    public const string Name = "RabbidLabClient";
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static int goodRounds;
    private CancellationTokenSource? stop;
    private Task? work;

    public ClientService()
    {
        ServiceName = Name;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true;
    }

    protected override void OnStart(string[] args)
    {
        Task.Run(Guard.StartAgainWhenEnded);
        stop = new CancellationTokenSource();
        var token = stop.Token;
        work = Task.Run(() => Start(token));
    }

    protected override void OnStop()
    {
        Halt();
    }

    protected override void OnShutdown()
    {
        Halt();
    }

    private void Halt()
    {
        stop?.Cancel();
        try
        {
            work?.Wait(TimeSpan.FromSeconds(10));
        }
        catch (AggregateException)
        {
            // stopping anyway
        }

        Agent.Bye();
    }

    // Windows waits for this to return
    protected override void OnSessionChange(SessionChangeDescription change)
    {
        Task.Run(() =>
        {
            try
            {
                Sessions.Changed(change.Reason, change.SessionId);
            }
            catch (Exception)
            {
                // one sign-in isn't told, that's all
            }
        });
    }

    private static async Task Start(CancellationToken stop)
    {
        await SecureFolder(stop).ConfigureAwait(false);
        Jobs.Sweep();
        if (Settings.Adopt())
        {
            Journal.Write("The Rabbid Lab Client was installed from its server's console and is connecting to that server.");
        }

        Logbook.Started(Agent.Version);
        Sessions.Start();
        await Task.WhenAll(
            Task.Run(() => Run(stop)),
            Task.Run(() => Orders.Listen(stop)),
            Task.Run(() => Pipe.Listen(stop)),
            Task.Run(() => Watch.Listen(stop)),
            Task.Run(() => Keeper.Watch(GuardService.Name, stop))).ConfigureAwait(false);
    }

    // nothing is read from the folder before it's really ours
    private static async Task SecureFolder(CancellationToken stop)
    {
        var isNoted = false;
        while (!Folder.Secure())
        {
            if (!isNoted)
            {
                isNoted = true;
                Journal.Write($"The Rabbid Lab Client is not running: {Folder.Data} was made by another account and cannot be moved aside. Delete or rename that folder; the client tries again every minute.");
            }

            await Task.Delay(Minute, stop).ConfigureAwait(false);
        }
    }

    private static async Task Run(CancellationToken stop)
    {
        var agent = new Agent();
        while (!stop.IsCancellationRequested)
        {
            EnsureTray();
            var status = await Round(agent, stop).ConfigureAwait(false);

            // the server hears right away when the network was blocked or unblocked here
            var wait = NetBlock.TakeChanged() ? TimeSpan.FromSeconds(3) : Status.Every(status.State);
            status.Next = DateTime.UtcNow + wait;
            status.Save();
            await Wait(wait, stop).ConfigureAwait(false);
        }
    }

    private static async Task<Status> Round(Agent agent, CancellationToken stop)
    {
        try
        {
            var status = await agent.Round(stop).ConfigureAwait(false);
            Rollback.Confirm(status);
            if (status.State is Status.Connected or Status.Waiting)
            {
                await FollowUp(status, stop).ConfigureAwait(false);
            }

            return status;
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            Problems.Note("client", $"Check-in with the server failed: {e.Message}");
            return new Status
            {
                State = Status.Unreachable,
                Problem = e.Message,
                Id = Status.Read()?.Id,
            };
        }
    }

    private static async Task FollowUp(Status status, CancellationToken stop)
    {
        // an update stops this service, and a running job with it
        if (!Jobs.Busy)
        {
            await Updater.Follow(status, stop).ConfigureAwait(false);
        }

        if (status.State == Status.Connected)
        {
            await InventorySender.Follow(stop).ConfigureAwait(false);
            await Sessions.Send(stop).ConfigureAwait(false);
        }

        // the one that installed us could still be running the first time
        goodRounds++;
        if (goodRounds == 2)
        {
            InstallTasks.Clear();
        }
    }

    // until the next round, or until somebody clicks Check in now
    private static async Task Wait(TimeSpan wait, CancellationToken stop)
    {
        var next = DateTime.UtcNow + wait;
        while (!stop.IsCancellationRequested)
        {
            // more left than we started with means the clock was set back
            var left = next - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || left > wait)
            {
                return;
            }

            var isAsked = await Pipe.Wait(left < Minute ? left : Minute, stop).ConfigureAwait(false);

            // no icon on the way out, it would hold the file an update replaces
            if (isAsked || stop.IsCancellationRequested)
            {
                return;
            }

            EnsureTray();
        }
    }

    // somebody could have signed in, or closed theirs
    private static void EnsureTray()
    {
        try
        {
            TrayStarter.Ensure();
        }
        catch (Exception)
        {
            // it gets another go in a minute
        }
    }
}
