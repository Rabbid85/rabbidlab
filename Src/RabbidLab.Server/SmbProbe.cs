using System.Net.Sockets;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>sends one of the SmbMessages to a computer</summary>
public static class SmbProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>empty when the computer hangs up. Throws when it can't even connect</summary>
    public static async Task<byte[]> Ask(string host, byte[] request, CancellationToken stop)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(Timeout);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, SmbMessages.Port, wait.Token);
        try
        {
            var stream = tcp.GetStream();
            await stream.WriteAsync(request, wait.Token);
            return await ReadMessage(stream, wait.Token);
        }
        catch (Exception problem) when (problem is IOException or SocketException)
        {
            return [];
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return [];
        }
    }

    private static async Task<byte[]> ReadMessage(NetworkStream stream, CancellationToken stop)
    {
        var start = new byte[SmbMessages.LengthSize];
        await stream.ReadExactlyAsync(start, stop);
        var message = new byte[SmbMessages.ReplyLength(start)];
        await stream.ReadExactlyAsync(message, stop);
        return message;
    }
}
