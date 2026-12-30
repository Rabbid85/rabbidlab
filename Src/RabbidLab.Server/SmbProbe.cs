using System.Buffers.Binary;
using System.Net.Sockets;

namespace RabbidLab.Server;

/// <summary>says hello over SMB without signing in: does it need signing, does it still speak SMBv1</summary>
public static class SmbProbe
{
    private const int Port = 445;
    private const int Session = 4; // the length in front of every message
    private const int Smb2Header = 64;
    private const int Smb1Header = 32;
    private const int MostAnswer = 65536;
    private const byte Smb1Negotiate = 0x72;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>SMB2 negotiate, offers 2.0.2 to 3.0.2</summary>
    public static byte[] Negotiate2()
    {
        ushort[] dialects = [0x0202, 0x0210, 0x0300, 0x0302];
        const int bodySize = 36;
        var message = StartMessage(Smb2Header + bodySize + dialects.Length * 2);

        var header = message.AsSpan(Session);
        header[0] = 0xFE;
        "SMB"u8.CopyTo(header[1..]);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], Smb2Header);
        BinaryPrimitives.WriteUInt16LittleEndian(header[14..], 1); // credits

        var body = header[Smb2Header..];
        BinaryPrimitives.WriteUInt16LittleEndian(body, bodySize);
        BinaryPrimitives.WriteUInt16LittleEndian(body[2..], (ushort) dialects.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(body[4..], 1); // we can sign, but don't ask for it
        Guid.NewGuid().TryWriteBytes(body[12..]);
        for (var i = 0; i < dialects.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(body[(bodySize + i * 2)..], dialects[i]);
        }
        return message;
    }

    /// <summary>SMB1 negotiate with only NT LM 0.12, a server with SMBv1 off hangs up on it</summary>
    public static byte[] Negotiate1()
    {
        var dialect = "\u0002NT LM 0.12\0"u8;
        var message = StartMessage(Smb1Header + 3 + dialect.Length);

        var header = message.AsSpan(Session);
        header[0] = 0xFF;
        "SMB"u8.CopyTo(header[1..]);
        header[4] = Smb1Negotiate;
        header[9] = 0x18; // paths in any case
        BinaryPrimitives.WriteUInt16LittleEndian(header[10..], 0x4001); // NT status codes, long names
        BinaryPrimitives.WriteUInt16LittleEndian(header[26..], 0xFEFF); // process id

        // no parameter words, so the byte in front of the length stays 0
        BinaryPrimitives.WriteUInt16LittleEndian(header[(Smb1Header + 1)..], (ushort) dialect.Length);
        dialect.CopyTo(header[(Smb1Header + 3)..]);
        return message;
    }

    /// <summary>null when it isn't an answer to our SMB2 negotiate</summary>
    public static bool? SigningRequired(byte[] reply)
    {
        if (reply.Length < Smb2Header + 4 || !StartsWith(reply, 0xFE) || BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(8)) != 0)
        {
            return null;
        }
        return (BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(Smb2Header + 2)) & 0x2) != 0;
    }

    /// <summary>true when it took the SMB1 dialect we offered</summary>
    public static bool Smb1Answered(byte[] reply)
    {
        if (reply.Length < Smb1Header + 3 || !StartsWith(reply, 0xFF) || reply[4] != Smb1Negotiate)
        {
            return false;
        }
        var status = BinaryPrimitives.ReadUInt32LittleEndian(reply.AsSpan(5));
        var dialect = BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(Smb1Header + 1));
        return status == 0 && reply[Smb1Header] >= 1 && dialect != 0xFFFF;
    }

    /// <summary>empty when the server hangs up. Throws when it can't even connect</summary>
    public static async Task<byte[]> Ask(string host, byte[] request, CancellationToken stop)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(Timeout);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, Port, wait.Token);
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
        var start = new byte[Session];
        await stream.ReadExactlyAsync(start, stop);
        var length = (start[1] << 16) | (start[2] << 8) | start[3];
        if (length is 0 or > MostAnswer)
        {
            return [];
        }

        var message = new byte[length];
        await stream.ReadExactlyAsync(message, stop);
        return message;
    }

    private static byte[] StartMessage(int length)
    {
        var message = new byte[Session + length];
        message[1] = (byte) (length >> 16);
        message[2] = (byte) (length >> 8);
        message[3] = (byte) length;
        return message;
    }

    private static bool StartsWith(byte[] reply, byte first) => reply[0] == first && reply.AsSpan(1, 3).SequenceEqual("SMB"u8);
}
