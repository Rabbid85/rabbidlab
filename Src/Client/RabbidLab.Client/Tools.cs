using System;
using System.ComponentModel;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the live tools for processes, services and the command line, all as SYSTEM</summary>
internal static class Tools
{
    public static bool Is(AccountOrder order) => order.Action
        is AccountOrder.Processes
        or AccountOrder.EndProcess
        or AccountOrder.Services
        or AccountOrder.ServiceDo
        or AccountOrder.Shell;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.Processes => ProcessTool.List(),
                AccountOrder.EndProcess => ProcessTool.End(order),
                AccountOrder.Services => ServiceTool.List(),
                AccountOrder.Shell => ShellTool.Run(order),
                _ => ServiceTool.Change(order),
            };
        }
        catch (Exception e) when (e
            is Win32Exception
            or InvalidOperationException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {Errors.MessageOf(e.InnerException ?? e)}.");
        }
    }
}
