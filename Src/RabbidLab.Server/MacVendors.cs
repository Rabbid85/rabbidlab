using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace RabbidLab.Server;

/// <summary>who made a network card, by the first half of its MAC</summary>
public static class MacVendors
{
    /// <summary>phones make up a MAC for each Wi-Fi network</summary>
    public const string Private = "Private address";

    private const int PrefixLength = 6;
    private const int MadeUpBit = 0x02;

    private static readonly Lazy<Dictionary<string, string>> Vendors = new(Load);

    public static string? Find(string? mac)
    {
        var hex = string.Concat((mac ?? "").Where(Uri.IsHexDigit));
        if (hex.Length < PrefixLength)
        {
            return null;
        }

        var firstByte = byte.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if ((firstByte & MadeUpBit) != 0)
        {
            return Private;
        }
        return Vendors.Value.GetValueOrDefault(hex[..PrefixLength]);
    }

    // each line is the prefix, a tab and the vendor
    private static Dictionary<string, string> Load()
    {
        var vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var packed = typeof(MacVendors).Assembly.GetManifestResourceStream("oui.tsv.gz")!;
        using var unpacked = new GZipStream(packed, CompressionMode.Decompress);
        using var reader = new StreamReader(unpacked, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (line.IndexOf('\t') == PrefixLength)
            {
                vendors[line[..PrefixLength]] = line[(PrefixLength + 1)..];
            }
        }
        return vendors;
    }
}
