using System;
using System.IO;
using System.Linq;
using System.ServiceProcess;

namespace RabbidLab.Shared;

/// <summary>what sensors read on the computer itself: a service's state, or a drive's free space</summary>
#if NET
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif
public static class SeatChecks
{
    public static bool Is(AccountOrder order) => order.Action is AccountOrder.Service or AccountOrder.Disk;

    public static AccountAnswer Do(AccountOrder order)
    {
        var name = order.Name?.Trim() ?? "";
        try
        {
            var answer = order.Action == AccountOrder.Service ? Service(name) : Disk(name);
            answer.Id = order.Id;
            return answer;
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows error on {Environment.MachineName}: {e.Message.Trim().TrimEnd('.')}.");
        }
    }

    private static AccountAnswer Service(string name)
    {
        var services = ServiceController.GetServices();
        try
        {
            var service = services.FirstOrDefault(one => IsSame(one.ServiceName, name))
                ?? services.FirstOrDefault(one => IsSame(one.DisplayName, name));
            if (service is null)
            {
                return AccountAnswer.Failed(null, $"Service {name} was not found on {Environment.MachineName}.");
            }

            return new AccountAnswer
            {
                Ok = true,
                State = service.Status.ToString(),
                StartType = service.StartType.ToString(),
                Detail = $"{service.DisplayName} ({service.ServiceName})",
            };
        }
        finally
        {
            foreach (var service in services)
            {
                service.Dispose();
            }
        }
    }

    private static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static AccountAnswer Disk(string name)
    {
        var drive = new DriveInfo(name.TrimEnd('\\', ':') + ":\\");
        if (!drive.IsReady)
        {
            return AccountAnswer.Failed(null, $"Drive {drive.Name.TrimEnd('\\')} is not ready on {Environment.MachineName}.");
        }

        return new AccountAnswer
        {
            Ok = true,
            Total = drive.TotalSize,
            Free = drive.AvailableFreeSpace,
            Detail = drive.VolumeLabel,
        };
    }
}
