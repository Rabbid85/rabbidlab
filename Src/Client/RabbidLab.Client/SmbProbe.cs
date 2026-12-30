using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>asks this computer's own file sharing what it takes</summary>
internal sealed class SmbProbe
{
    private const int AnswerWithin = 3000;

    private SmbProbe(bool? isSigningRequired, bool hasSmb1)
    {
        IsSigningRequired = isSigningRequired;
        HasSmb1 = hasSmb1;
    }

    /// <summary>null when the answer made no sense</summary>
    public bool? IsSigningRequired { get; }

    public bool HasSmb1 { get; }

    /// <summary>null when nothing shares files here</summary>
    public static SmbProbe? Read()
    {
        if (Ask(SmbMessages.Smb2Request()) is not { } reply)
        {
            return null;
        }

        var oldReply = Ask(SmbMessages.Smb1Request());
        var hasSmb1 = oldReply is not null && SmbMessages.AcceptsSmb1(oldReply);
        return new SmbProbe(SmbMessages.RequiresSigning(reply), hasSmb1);
    }

    // empty when it hangs up on us, null when nothing is there
    private static byte[]? Ask(byte[] request)
    {
        using var connection = new TcpClient { ReceiveTimeout = AnswerWithin, SendTimeout = AnswerWithin };
        try
        {
            if (!connection.ConnectAsync(IPAddress.Loopback, SmbMessages.Port).Wait(AnswerWithin))
            {
                return null;
            }
        }
        catch (AggregateException)
        {
            return null;
        }

        try
        {
            var stream = connection.GetStream();
            stream.Write(request, 0, request.Length);
            var start = Streams.ReadExactly(stream, SmbMessages.LengthSize);
            return Streams.ReadExactly(stream, SmbMessages.ReplyLength(start));
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            return Array.Empty<byte>();
        }
    }
}
