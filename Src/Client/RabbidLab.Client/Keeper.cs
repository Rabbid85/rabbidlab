using System;
using System.ComponentModel;
using System.IO;
using System.Security;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>looks after our other service. Two minutes down and it's started, if that doesn't help the client is repaired</summary>
internal sealed class Keeper
{
    private const int MostStarts = 3;
    private const int MostRepairs = 3;

    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DownFor = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan BetweenRepairs = TimeSpan.FromHours(1);

    private readonly string service;
    private DateTime? downSince;
    private DateTime lastRepair = DateTime.MinValue;
    private int starts;
    private int repairs;

    private Keeper(string service)
    {
        this.service = service;
    }

    public static async Task Watch(string service, CancellationToken stop)
    {
        var keeper = new Keeper(service);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CheckEvery, stop).ConfigureAwait(false);
                keeper.Check();
            }
            catch (TaskCanceledException)
            {
                return;
            }
            catch (Exception e) when (IsExpected(e))
            {
                // looked at again in half a minute
            }
        }
    }

    /// <summary>null when Windows has no such service</summary>
    internal static ServiceControllerStatus? StateOf(string service)
    {
        try
        {
            using var controller = new ServiceController(service);
            return controller.Status;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Windows Installer is busy, with us or with anything else</summary>
    internal static bool Installing()
    {
        try
        {
            if (!Mutex.TryOpenExisting(@"Global\_MSIExecute", out var running))
            {
                return false;
            }

            running.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // there, just not for us
            return true;
        }
    }

    private void Check()
    {
        if (Removal.Allowed || Installing())
        {
            downSince = null;
            return;
        }

        var state = StateOf(service);
        if (state is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
        {
            downSince = null;
            starts = 0;
            return;
        }

        var now = DateTime.UtcNow;
        downSince ??= now;
        if (now - downSince < DownFor)
        {
            return;
        }

        if (state is not null && starts < MostStarts)
        {
            starts++;
            Start();
            Journal.Write($"The {service} service was not running on this locked computer. The Rabbid Lab client started it again.");
            return;
        }

        if (repairs < MostRepairs && now - lastRepair > BetweenRepairs)
        {
            repairs++;
            lastRepair = now;
            var isRepairing = Repair();
            TellAboutRepair(state is null ? "missing" : "not starting", isRepairing);
            downSince = null;
            starts = 0;
        }
    }

    // somebody may have disabled it
    private void Start()
    {
        WindowsTool.Run("sc.exe", $"config {service} start= auto", TimeSpan.FromSeconds(10));
        using var controller = new ServiceController(service);
        if (controller.Status == ServiceControllerStatus.Stopped)
        {
            controller.Start();
        }
    }

    private void TellAboutRepair(string trouble, bool isRepairing)
    {
        if (isRepairing)
        {
            Journal.Write($"The {service} service was {trouble} on this locked computer. The Rabbid Lab client is being repaired.");
            Problems.Note("client", $"The {service} service was {trouble}. The client was repaired.");
            return;
        }

        Journal.Write($"The {service} service is {trouble} on this locked computer, and the Rabbid Lab client could not start its repair.");
        Problems.Note("client", $"The {service} service was {trouble}. The repair could not be started.");
    }

    private static bool Repair()
    {
        // after a rollback the installer still has the client that didn't work
        if (Rollback.Failed is not null || Removal.ProductCode() is not { } product)
        {
            return false;
        }

        var log = Folder.Kept("repair.log");
        WindowsTool.StartInstaller($"/i {product} REINSTALL=ALL REINSTALLMODE=amus /qn /norestart /l*v \"{log}\"");
        return true;
    }

    private static bool IsExpected(Exception e) =>
        e is InvalidOperationException
            or Win32Exception
            or IOException
            or UnauthorizedAccessException
            or SecurityException
            or System.ServiceProcess.TimeoutException;
}
