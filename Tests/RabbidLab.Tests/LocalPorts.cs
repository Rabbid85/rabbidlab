using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.DependencyInjection;

namespace RabbidLab.Tests;

/// <summary>Keeps a console started in a test on this computer: Windows Firewall asks about any program that listens for others.</summary>
internal static class LocalPorts
{
    /// <summary>Swaps each socket the console listens on for one on 127.0.0.1 with the same port.</summary>
    public static void ListenHereOnly(this WebApplicationBuilder builder) =>
        builder.Services.PostConfigure<SocketTransportOptions>(sockets =>
        {
            var real = sockets.CreateBoundListenSocket;
            sockets.CreateBoundListenSocket = endpoint =>
            {
                int port;
                using (var bound = real(endpoint))
                {
                    port = ((IPEndPoint) bound.LocalEndPoint!).Port;
                }

                var here = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                here.Bind(new IPEndPoint(IPAddress.Loopback, port));
                return here;
            };
        });
}
