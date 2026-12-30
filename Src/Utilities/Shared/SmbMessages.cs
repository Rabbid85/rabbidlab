using System;
using System.Text;

namespace RabbidLab.Shared;

/// <summary>
/// says hello over SMB without signing in, to see if signing is required and if SMBv1 is still on.
/// The client asks its own computer, the server asks the domain controllers
/// </summary>
public static class SmbMessages
{
    public const int Port = 445;

    /// <summary>every message has its length in front, in 4 bytes</summary>
    public const int LengthSize = 4;

    private const int LongestReply = 65536;
    private const int Smb2HeaderSize = 64;
    private const int Smb1HeaderSize = 32;
    private const byte Smb1Negotiate = 0x72;

    private static readonly byte[] Smb1Mark = { 0xFF, (byte) 'S', (byte) 'M', (byte) 'B' };
    private static readonly byte[] Smb2Mark = { 0xFE, (byte) 'S', (byte) 'M', (byte) 'B' };

    // 2.0.2 to 3.0.2
    private static readonly int[] Dialects = { 0x0202, 0x0210, 0x0300, 0x0302 };

    public static byte[] Smb2Request()
    {
        const int start = LengthSize + Smb2HeaderSize;
        const int bodySize = 36;
        var request = NewRequest(Smb2Mark, Smb2HeaderSize + bodySize + Dialects.Length * 2);
        Write16(request, LengthSize + 4, Smb2HeaderSize);
        Write16(request, LengthSize + 14, 1); // credits

        Write16(request, start, bodySize);
        Write16(request, start + 2, Dialects.Length);
        Write16(request, start + 4, 1); // we can sign, but don't ask for it
        Guid.NewGuid().ToByteArray().CopyTo(request, start + 12);
        for (var i = 0; i < Dialects.Length; i++)
        {
            Write16(request, start + bodySize + i * 2, Dialects[i]);
        }

        return request;
    }

    /// <summary>a computer with SMBv1 off just hangs up on this</summary>
    public static byte[] Smb1Request()
    {
        var dialect = Encoding.ASCII.GetBytes("\u0002NT LM 0.12\0");
        var request = NewRequest(Smb1Mark, Smb1HeaderSize + 3 + dialect.Length);
        request[LengthSize + 4] = Smb1Negotiate;
        request[LengthSize + 9] = 0x18; // paths in any case
        Write16(request, LengthSize + 10, 0x4001); // NT status codes, long names
        Write16(request, LengthSize + 26, 0xFEFF); // process id

        // no parameter words, so the byte in front of the length stays 0
        Write16(request, LengthSize + Smb1HeaderSize + 1, dialect.Length);
        dialect.CopyTo(request, LengthSize + Smb1HeaderSize + 3);
        return request;
    }

    /// <summary>how long the reply is, 0 when that makes no sense</summary>
    public static int ReplyLength(byte[] start)
    {
        var length = (start[1] << 16) | (start[2] << 8) | start[3];
        return length <= LongestReply ? length : 0;
    }

    /// <summary>null when it isn't an answer to our SMB2 request</summary>
    public static bool? RequiresSigning(byte[] reply)
    {
        const int mode = 66;
        if (reply.Length < mode + 2 || !StartsWith(reply, Smb2Mark) || BitConverter.ToUInt32(reply, 8) != 0)
        {
            return null;
        }

        return (BitConverter.ToUInt16(reply, mode) & 0x2) != 0;
    }

    /// <summary>true when it took the SMBv1 dialect we offered</summary>
    public static bool AcceptsSmb1(byte[] reply)
    {
        const int dialect = 33;
        if (reply.Length < dialect + 2 || !StartsWith(reply, Smb1Mark) || reply[4] != Smb1Negotiate)
        {
            return false;
        }

        var status = BitConverter.ToUInt32(reply, 5);
        var hasWords = reply[Smb1HeaderSize] >= 1;
        return status == 0 && hasWords && BitConverter.ToUInt16(reply, dialect) != 0xFFFF;
    }

    private static byte[] NewRequest(byte[] mark, int length)
    {
        var request = new byte[LengthSize + length];
        request[1] = (byte) (length >> 16);
        request[2] = (byte) (length >> 8);
        request[3] = (byte) length;
        mark.CopyTo(request, LengthSize);
        return request;
    }

    private static bool StartsWith(byte[] reply, byte[] mark)
    {
        for (var i = 0; i < mark.Length; i++)
        {
            if (reply[i] != mark[i])
            {
                return false;
            }
        }

        return true;
    }

    private static void Write16(byte[] bytes, int at, int value)
    {
        bytes[at] = (byte) value;
        bytes[at + 1] = (byte) (value >> 8);
    }
}
