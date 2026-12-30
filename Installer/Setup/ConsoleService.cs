using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace RabbidLab.Setup;

/// <summary>the Windows service the console runs as</summary>
internal sealed class ConsoleService(SetupLog log)
{
    public const string Name = Edition.Id;

    private const int AlreadyRunning = 1056;
    private static readonly TimeSpan ForStopping = TimeSpan.FromSeconds(60);

    private bool wasRunning;

    public static bool IsInstalled
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Name);
            return key != null;
        }
    }

    public void Install(string server)
    {
        var verb = IsInstalled ? "config" : "create";
        SystemCommand.Run(log, "sc.exe", $"{verb} {Name} binPath= \"\\\"{server}\\\"\" start= delayed-auto DisplayName= \"{Edition.Name} Server\"");
        SystemCommand.Run(log, "sc.exe", $"description {Name} \"Hosts the {Edition.Name} web console for managing a homelab and Active Directory.\"");
        SystemCommand.Run(log, "sc.exe", $"failure {Name} reset= 86400 actions= restart/60000/restart/60000/restart/300000");
        log.Write("The Rabbid Lab service runs as Local System, starts automatically with Windows (delayed start), and restarts if it stops.");
    }

    public void Delete()
    {
        const int alreadyMarkedForDeletion = 1072;
        if (IsInstalled)
        {
            SystemCommand.Run(log, "sc.exe", $"delete {Name}", 0, alreadyMarkedForDeletion);
        }
    }

    public void Stop()
    {
        if (!IsInstalled)
        {
            return;
        }

        using var service = new ServiceController(Name);
        if (service.Status == ServiceControllerStatus.Stopped)
        {
            return;
        }

        wasRunning = true;
        Stop(service);
        log.Write("Stopped the service.");
    }

    /// <summary>starts it and waits until the console answers; a ServiceStartException says what to do when it doesn't</summary>
    public void Start(int port, string server, bool isExcluded)
    {
        var since = DateTime.UtcNow;
        using (var service = new ServiceController(Name))
        {
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                StartNow(service, server, isExcluded);
            }

            var until = DateTime.UtcNow.AddSeconds(90);
            while (DateTime.UtcNow < until)
            {
                service.Refresh();
                if (service.Status == ServiceControllerStatus.Stopped)
                {
                    throw Crashed(server, since);
                }

                if (service.Status == ServiceControllerStatus.Running && Answers(port))
                {
                    log.Write("The service is running and responding.");
                    return;
                }

                Thread.Sleep(500);
            }
        }

        log.Write($"The service is running but nothing answers on port {port}.");
        throw NotStarted(new StartProblem { BlockedBy = BlockedBy.NoAnswer, Server = server, Error = port.ToString() }, null);
    }

    /// <summary>tries every two seconds, Defender needs a moment to see a new exclusion</summary>
    public static void TryStartFor(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (DateTime.UtcNow < until)
        {
            using var service = new ServiceController(Name);
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                return;
            }

            try
            {
                service.Start();
                return;
            }
            catch (InvalidOperationException)
            {
                Thread.Sleep(2000);
            }
        }
    }

    /// <summary>after a failed update; false when it stays stopped</summary>
    public bool StartAgainIfStopped()
    {
        if (!wasRunning)
        {
            return true;
        }

        try
        {
            using var service = new ServiceController(Name);

            // slow to stop is a reason an update fails, starting it before it's down does nothing
            if (service.Status == ServiceControllerStatus.StopPending)
            {
                service.WaitForStatus(ServiceControllerStatus.Stopped, ForStopping);
            }

            if (service.Status == ServiceControllerStatus.Stopped)
            {
                service.Start();
            }

            service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            log.Write("Started the service again.");
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException || e is System.ServiceProcess.TimeoutException || e is Win32Exception)
        {
            log.Write("The service is stopped, and Setup could not start it again: " + e.Message);
            return false;
        }
    }

    /// <summary>stop, start or restart; says how it went</summary>
    public static string Control(string action)
    {
        if (!IsInstalled)
        {
            return "Rabbid Lab is not installed on this computer. Run Rabbid Lab Setup to install it.";
        }

        using var service = new ServiceController(Name);
        if (action == "stop" || action == "restart")
        {
            Stop(service);
        }

        if (action == "stop")
        {
            return "The Rabbid Lab service is stopped. It starts again when you open Rabbid Lab from the Start menu or restart the computer.";
        }

        if (service.Status == ServiceControllerStatus.Stopped)
        {
            service.Start();
        }

        service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
        return action == "restart" ? "The Rabbid Lab service restarted. Wait a few seconds before you open the console." : "The Rabbid Lab service is running.";
    }

    // windows refuses to stop a service that is still starting, such as right after a boot
    private static void Stop(ServiceController service)
    {
        var until = DateTime.UtcNow + ForStopping;
        while (service.Status == ServiceControllerStatus.StartPending && DateTime.UtcNow < until)
        {
            Thread.Sleep(500);
            service.Refresh();
        }

        if (service.Status == ServiceControllerStatus.Stopped)
        {
            return;
        }

        if (service.Status != ServiceControllerStatus.StopPending)
        {
            service.Stop();
        }

        service.WaitForStatus(ServiceControllerStatus.Stopped, ForStopping);
    }

    private void StartNow(ServiceController service, string server, bool isExcluded)
    {
        try
        {
            service.Start();
        }
        catch (InvalidOperationException e) when (e.InnerException is Win32Exception error)
        {
            if (error.NativeErrorCode != AlreadyRunning)
            {
                throw NotStarted(StartProblem.From(error, server, isExcluded, log), e);
            }
        }
    }

    private static bool Answers(int port)
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync("localhost", port).Wait(2000);
        }
        catch (Exception e) when (e is SocketException || e.InnerException is SocketException)
        {
            return false;
        }
    }

    private ServiceStartException Crashed(string server, DateTime since)
    {
        string reason = null;
        for (var i = 0; i < 8 && reason == null; i++)
        {
            // .NET logs the error a moment after the program is gone
            Thread.Sleep(500);
            reason = StartProblem.CrashReason(server, since);
        }

        log.Write("The service started and then stopped" + (reason != null ? ": " + reason : ". Windows recorded no reason."));
        return NotStarted(new StartProblem { BlockedBy = BlockedBy.Crash, Server = server, Error = reason }, null);
    }

    private static ServiceStartException NotStarted(StartProblem problem, Exception inner) =>
        new ServiceStartException(StartFixes.For(problem), inner);
}
