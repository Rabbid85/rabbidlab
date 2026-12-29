using System.Buffers.Binary;
using System.Text;

namespace RabbidLab.Server;

/// <summary>looks in the file itself, servers send icons as all kinds of types</summary>
internal static class IconFile
{
    public const string Ico = "image/x-icon";

    private const int IcoHeader = 6;
    private const int IcoEntry = 16;

    private static ReadOnlySpan<byte> PngStart => [0x89, 0x50, 0x4E, 0x47];
    private static ReadOnlySpan<byte> IcoStart => [0, 0, 1, 0];
    private static ReadOnlySpan<byte> JpegStart => [0xFF, 0xD8];

    // Side is in pixels
    private readonly record struct Picture(int Entry, int Side, long Start, long Size);

    /// <summary>null when it isn't a picture</summary>
    public static string? TypeOf(ReadOnlySpan<byte> file, string? sentAs)
    {
        if (file.StartsWith(PngStart))
        {
            return "image/png";
        }
        if (file.StartsWith(IcoStart))
        {
            return IsWholeIco(file) ? Ico : null;
        }
        if (file.StartsWith(JpegStart))
        {
            return "image/jpeg";
        }
        if (file.StartsWith("GIF"u8))
        {
            return "image/gif";
        }
        if (file.Length > 12 && file.StartsWith("RIFF"u8) && file[8..].StartsWith("WEBP"u8))
        {
            return "image/webp";
        }
        return IsSvg(file, sentAs) ? "image/svg+xml" : null;
    }

    private static bool IsSvg(ReadOnlySpan<byte> file, string? sentAs)
    {
        var start = Encoding.UTF8.GetString(file[..Math.Min(file.Length, 4096)]).TrimStart();
        if (start.StartsWith("<svg", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // a web page can have an svg in it too
        var isXml = start.StartsWith("<?xml", StringComparison.Ordinal) || start.StartsWith('<') && sentAs == "image/svg+xml";
        return isXml && start.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    // some are cut off, or have nothing in them
    private static bool IsWholeIco(ReadOnlySpan<byte> file)
    {
        if (file.Length < IcoHeader + IcoEntry || PictureCount(file) == 0)
        {
            return false;
        }
        var first = PictureAt(file, 0);
        return first.Size > 0 && first.Start + first.Size <= file.Length;
    }

    private static int PictureCount(ReadOnlySpan<byte> ico) => BinaryPrimitives.ReadUInt16LittleEndian(ico[4..]);

    private static Picture PictureAt(ReadOnlySpan<byte> ico, int number)
    {
        var entry = IcoHeader + number * IcoEntry;
        var side = ico[entry] == 0 ? 256 : ico[entry];
        var size = BinaryPrimitives.ReadUInt32LittleEndian(ico[(entry + 8)..]);
        var start = BinaryPrimitives.ReadUInt32LittleEndian(ico[(entry + 12)..]);
        return new Picture(entry, side, start, size);
    }

    /// <summary>the largest picture in an .ico that fits, on its own. Null when none do</summary>
    public static byte[]? Largest(ReadOnlySpan<byte> ico, int limit)
    {
        Picture? largest = null;
        var count = Math.Min(PictureCount(ico), (ico.Length - IcoHeader) / IcoEntry);
        for (var i = 0; i < count; i++)
        {
            var picture = PictureAt(ico, i);
            var fits = picture.Size > 0
                && picture.Size <= limit - IcoHeader - IcoEntry
                && picture.Start + picture.Size <= ico.Length;
            if (fits && (largest is null || picture.Side > largest.Value.Side))
            {
                largest = picture;
            }
        }
        return largest is { } found ? OnItsOwn(ico, found) : null;
    }

    private static byte[] OnItsOwn(ReadOnlySpan<byte> ico, Picture picture)
    {
        var data = ico.Slice((int) picture.Start, (int) picture.Size);
        if (data.StartsWith(PngStart))
        {
            return data.ToArray();
        }

        var file = new byte[IcoHeader + IcoEntry + data.Length];
        IcoStart.CopyTo(file);
        file[4] = 1;
        ico.Slice(picture.Entry, IcoEntry).CopyTo(file.AsSpan(IcoHeader));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(IcoHeader + 12), IcoHeader + IcoEntry);
        data.CopyTo(file.AsSpan(IcoHeader + IcoEntry));
        return file;
    }
}
