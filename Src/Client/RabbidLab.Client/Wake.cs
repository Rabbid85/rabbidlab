using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>wakes another computer on this one's network for the server, broadcasts don't cross routers</summary>
internal static class Wake
{
    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Wake;

    public static AccountAnswer Do(AccountOrder order)
    {
        var macs = (order.Macs ?? new List<string>())
            .Select(WakeOnLan.Mac)
            .OfType<byte[]>()
            .GroupBy(WakeOnLan.Text)
            .Select(same => same.First())
            .Take(WakeOnLan.Most)
            .ToList();
        if (macs.Count == 0)
        {
            return AccountAnswer.Failed(order.Id, "No valid MAC address to wake.");
        }

        var sent = 0;
        try
        {
            foreach (var (address, prefix) in WakeOnLan.Networks())
            {
                sent += WakeOnLan.Send(address, prefix, macs);
            }
        }
        catch (Exception e) when (e is SocketException or NetworkInformationException)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} could not send the wake-up packet: {Errors.MessageOf(e)}.");
        }

        if (sent == 0)
        {
            return AccountAnswer.Failed(order.Id, $"{Machine.Name} has no active network connection to send the wake-up packet on.");
        }

        return new AccountAnswer { Id = order.Id, Ok = true };
    }
}
