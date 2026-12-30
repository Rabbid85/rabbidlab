using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.ServiceProcess;
using RabbidLab.Shared;
using TimeoutException = System.ServiceProcess.TimeoutException;

namespace RabbidLab.Client;

/// <summary>lists the services, and starts, stops or restarts one</summary>
internal static class ServiceTool
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    public static AccountAnswer List()
    {
        var rows = new List<List<string>>();
        foreach (var service in ServiceController.GetServices())
        {
            using (service)
            {
                try
                {
                    var status = service.Status;
                    var row = new List<string>
                    {
                        service.DisplayName,
                        service.ServiceName,
                        status.ToString(),
                        StartType(service),
                        status == ServiceControllerStatus.Running && service.CanStop ? "1" : "0",
                    };
                    rows.Add(row);
                }
                catch (Exception e) when (IsGone(e))
                {
                    // removed just now
                }
            }
        }

        return new AccountAnswer
        {
            Ok = true,
            Columns = new List<string> { "display", "name", "status", "start", "canStop" },
            Rows = rows,
        };
    }

    private static string StartType(ServiceController service)
    {
        try
        {
            var type = service.StartType;
            return type == ServiceStartMode.Automatic && IsDelayed(service.ServiceName) ? "Automatic (delayed)" : type.ToString();
        }
        catch (Exception e) when (IsGone(e))
        {
            return "";
        }
    }

    private static bool IsDelayed(string service)
    {
        try
        {
            return MachineKey.Number($@"SYSTEM\CurrentControlSet\Services\{service}", "DelayedAutostart") == 1;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return false;
        }
    }

    private static bool IsGone(Exception e) => e is InvalidOperationException or Win32Exception;

    /// <summary>Name has the service, Query start, stop or restart. What depends on it stops first, a restart starts it again</summary>
    public static AccountAnswer Change(AccountOrder order)
    {
        if (order.Query is not ("start" or "stop" or "restart"))
        {
            return AccountAnswer.Failed(order.Id, "Select Start, Stop or Restart.");
        }

        var services = ServiceController.GetServices();
        try
        {
            var service = services.FirstOrDefault(one => string.Equals(one.ServiceName, order.Name, StringComparison.OrdinalIgnoreCase));
            return service is null
                ? AccountAnswer.Failed(order.Id, $"The service {order.Name} was not found on {Machine.Name}.")
                : Change(order, service);
        }
        finally
        {
            Dispose(services);
        }
    }

    private static AccountAnswer Change(AccountOrder order, ServiceController service)
    {
        var isStarting = order.Query == "start";
        if (!isStarting && string.Equals(service.ServiceName, ClientService.Name, StringComparison.OrdinalIgnoreCase))
        {
            return AccountAnswer.Failed(order.Id, "The client cannot stop or restart its own service. Restart the computer, or update the client from Actions.");
        }

        var hasToStop = !isStarting && service.Status != ServiceControllerStatus.Stopped;
        if (hasToStop && !service.CanStop)
        {
            return AccountAnswer.Failed(order.Id, $"{service.DisplayName} does not accept a stop request.");
        }

        var doing = "stop";
        var dependents = hasToStop ? service.DependentServices : Array.Empty<ServiceController>();
        try
        {
            var stopped = new List<ServiceController>();
            if (hasToStop)
            {
                // one that stops can take the next one with it, so each is looked at when it's its turn
                foreach (var dependent in dependents.Where(dependent => dependent.Status != ServiceControllerStatus.Stopped))
                {
                    stopped.Add(dependent);
                    Stop(dependent);
                }

                Stop(service);
            }

            if (order.Query != "stop")
            {
                doing = "start";
                Start(service);
                stopped.ForEach(Start);
            }
        }
        catch (TimeoutException)
        {
            var still = doing == "stop" ? "stopping" : "starting";
            return AccountAnswer.Failed(order.Id, $"{service.DisplayName} did not {doing} within {Wait.TotalSeconds:0} seconds on {Machine.Name}. It may still be {still}.");
        }
        finally
        {
            Dispose(dependents);
        }

        service.Refresh();
        return new AccountAnswer
        {
            Ok = true,
            State = service.Status.ToString(),
            Detail = service.DisplayName,
        };
    }

    private static void Stop(ServiceController service)
    {
        service.Stop();
        service.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
    }

    private static void Start(ServiceController service)
    {
        service.Refresh();
        if (service.Status == ServiceControllerStatus.Stopped)
        {
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, Wait);
        }
    }

    private static void Dispose(ServiceController[] services)
    {
        foreach (var service in services)
        {
            service.Dispose();
        }
    }
}
