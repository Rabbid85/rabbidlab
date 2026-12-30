using System.IO;

namespace RabbidLab.Client;

internal static class Streams
{
    /// <summary>throws when it ends before that</summary>
    public static byte[] ReadExactly(Stream stream, int length)
    {
        var bytes = new byte[length];
        var done = 0;
        while (done < length)
        {
            var count = stream.Read(bytes, done, length - done);
            if (count == 0)
            {
                throw new EndOfStreamException("It ended too early.");
            }

            done += count;
        }

        return bytes;
    }
}
