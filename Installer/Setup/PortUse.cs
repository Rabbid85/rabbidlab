using System;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace RabbidLab.Setup;

/// <summary>finds out who has a port</summary>
internal static class PortUse
{
    /// <summary>IIS and other web servers listen through it, and Rabbid Lab can share port 80 with them by name</summary>
    public const string HttpSys = "the Windows HTTP service (HTTP.sys)";

    private const uint SystemProcess = 4;

    /// <summary>a service's or program's name; null when the port is free or Rabbid Lab's own</summary>
    public static string UsedBy(int port)
    {
        if (IsFree(port))
        {
            return null;
        }

        try
        {
            var process = Listener(port);
            if (process == null)
            {
                return "another program";
            }

            var service = ServiceIn(process.Value);
            if (service != null)
            {
                var isOurs = string.Equals((string) service["Name"], ConsoleService.Name, StringComparison.OrdinalIgnoreCase);
                return isOurs ? null : (string) service["DisplayName"];
            }

            return process == SystemProcess ? HttpSys : Process.GetProcessById((int) process.Value).ProcessName;
        }
        catch (Exception e) when (e is ManagementException
            || e is COMException
            || e is ArgumentException
            || e is InvalidOperationException
            || e is UnauthorizedAccessException)
        {
            return "another program";
        }
    }

    private static bool IsFree(int port)
    {
        var hasIPv6 = Socket.OSSupportsIPv6;
        try
        {
            var family = hasIPv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
            using var socket = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
            if (hasIPv6)
            {
                socket.DualMode = true;
            }

            socket.Bind(new IPEndPoint(hasIPv6 ? IPAddress.IPv6Any : IPAddress.Any, port));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static uint? Listener(int port)
    {
        const int listening = 2;
        var query = $"SELECT OwningProcess FROM MSFT_NetTCPConnection WHERE LocalPort = {port} AND State = {listening}";
        using var searcher = new ManagementObjectSearcher(@"root\StandardCimv2", query);
        var connection = searcher.Get().Cast<ManagementBaseObject>().FirstOrDefault();
        return connection == null ? (uint?) null : Convert.ToUInt32(connection["OwningProcess"]);
    }

    private static ManagementBaseObject ServiceIn(uint process)
    {
        using var searcher = new ManagementObjectSearcher($"SELECT Name, DisplayName FROM Win32_Service WHERE ProcessId = {process}");
        return searcher.Get().Cast<ManagementBaseObject>().FirstOrDefault();
    }
}
