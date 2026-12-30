using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;

namespace RabbidLab.Server;

/// <summary>a port taken before Kestrel starts. A failed bind in Kestrel would stop the whole server</summary>
internal static class HeldPort
{
    /// <summary>bound the way Kestrel does it, null when another program has the port</summary>
    public static Socket? Bind(int port)
    {
        var isDual = Socket.OSSupportsIPv6;
        var family = isDual ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        var socket = new Socket(family, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            if (isDual)
            {
                socket.DualMode = true;
            }

            socket.Bind(new IPEndPoint(isDual ? IPAddress.IPv6Any : IPAddress.Any, port));
            return socket;
        }
        catch (SocketException)
        {
            socket.Dispose();
            return null;
        }
    }

    /// <summary>Kestrel listens on this socket instead of binding the port itself</summary>
    public static void GiveToKestrel(IServiceCollection services, int port, Socket socket)
    {
        Socket? waiting = socket;
        services.Configure<SocketTransportOptions>(options =>
        {
            var before = options.CreateBoundListenSocket;
            options.CreateBoundListenSocket = endpoint =>
            {
                var isOurs = endpoint is IPEndPoint ip && ip.Port == port;
                return isOurs && Interlocked.Exchange(ref waiting, null) is { } held ? held : before(endpoint);
            };
        });
    }
}
