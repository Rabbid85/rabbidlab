using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>
/// The client's second service (RabbidLabClientGuard, this same program run with --guard). It does one thing: keeps the
/// Rabbid Lab Client service there and running (Keeper), as that service keeps this one. Someone who stops or removes
/// one finds the other has put it back.
/// </summary>
internal sealed class GuardService : ServiceBase
{
    public const string Name = "RabbidLabClientGuard";
    private CancellationTokenSource? stop;

    public GuardService()
    {
        ServiceName = Name;
        CanStop = true;
        CanShutdown = true;
    }

    protected override void OnStart(string[] args)
    {
        stop = new CancellationTokenSource();
        var token = stop.Token;
        Task.Run(() => Keeper.Watch(ClientService.Name, token));
    }

    protected override void OnStop() => stop?.Cancel();

    protected override void OnShutdown() => stop?.Cancel();
}

/// <summary>
/// One of the client's two services keeping the other: started again when it has been stopped for two minutes, and
/// repaired (Windows Installer's own repair of this client, which puts its services and files back) when it is gone or
/// will not start. Only on a computer that is locked to its server: where uninstalling is allowed, nothing is kept. And
/// never while an installer is running, so an update or an uninstall is left alone. A repair is tried three times at
/// most while this service runs, an hour apart.
/// </summary>
internal static class Keeper
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DownFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RepairEvery = TimeSpan.FromHours(1);
    private const int MostRepairs = 3;

    public static async Task Watch(string other, CancellationToken stop)
    {
        DateTime? down = null; // since when the other service has not been running
        var starts = 0;
        var repairs = 0;
        var repaired = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Look, stop).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                return;
            }
            try
            {
                if (Removal.Allowed || Installing())
                {
                    down = null;
                    continue;
                }
                var state = StateOf(other);
                if (state is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
                {
                    (down, starts) = (null, 0);
                    continue;
                }
                down ??= DateTime.UtcNow;
                if (DateTime.UtcNow - down < DownFor)
                {
                    continue;
                }
                // Stopped: started again, with its start put back to automatic. Three tries, then it is taken as broken.
                if (state is not null && starts < 3)
                {
                    starts++;
                    Start(other);
                    Journal.Write($"The {other} service was not running on this locked computer. The Rabbid Lab client started it again.");
                    continue;
                }
                // Gone, or it will not start: Windows Installer puts this client's services and files back.
                if (repairs < MostRepairs && DateTime.UtcNow - repaired > RepairEvery)
                {
                    repairs++;
                    repaired = DateTime.UtcNow;
                    var went = Repair();
                    Journal.Write(went ? $"The {other} service was {(state is null ? "missing" : "not starting")} on this locked computer. The Rabbid Lab client is being repaired."
                        : $"The {other} service is {(state is null ? "missing" : "not starting")} on this locked computer, and the Rabbid Lab client could not start its repair.");
                    Problems.Note("client", $"The {other} service was {(state is null ? "missing" : "not starting")}. {(went ? "The client was repaired." : "The repair could not be started.")}");
                    (down, starts) = (null, 0);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or IOException or UnauthorizedAccessException or System.Security.SecurityException or System.ServiceProcess.TimeoutException)
            {
                // Looked at again in half a minute.
            }
        }
    }

    /// <summary>The other service's state, or null when Windows has no such service.</summary>
    internal static ServiceControllerStatus? StateOf(string service)
    {
        try
        {
            using var s = new ServiceController(service);
            return s.Status;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Whether Windows Installer is in the middle of an install, an update or an uninstall of anything.</summary>
    internal static bool Installing()
    {
        try
        {
            if (Mutex.TryOpenExisting(@"Global\_MSIExecute", out var running))
            {
                running.Dispose();
                return true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            return true; // it is there, and not ours to open
        }
        return false;
    }

    // Its start back to automatic (someone may have disabled it), then started.
    private static void Start(string service)
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        using (var set = Process.Start(new ProcessStartInfo(Path.Combine(system, "sc.exe"), $"config {service} start= auto") { UseShellExecute = false, CreateNoWindow = true }))
        {
            set?.WaitForExit(10000);
        }
        using var s = new ServiceController(service);
        if (s.Status == ServiceControllerStatus.Stopped)
        {
            s.Start();
        }
    }

    // Windows Installer's repair of this client, quietly: every file and both services as its installer has them.
    private static bool Repair()
    {
        if (Removal.ProductCode() is not { } product)
        {
            return false;
        }
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        using var repair = Process.Start(new ProcessStartInfo(Path.Combine(system, "msiexec.exe"), $"/i {product} REINSTALL=ALL REINSTALLMODE=amus /qn /norestart /l*v \"{Folder.Kept("repair.log")}\"") { UseShellExecute = false, CreateNoWindow = true });
        return repair is not null;
    }
}
