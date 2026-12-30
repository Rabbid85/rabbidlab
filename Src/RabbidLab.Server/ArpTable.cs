using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>the MAC of every address this server talked to lately</summary>
public static class ArpTable
{
    // MIB_IPNETTABLE: a count, then a row each of index, MAC length, 8 bytes of MAC, address and type
    private const int RowSize = 24;
    private const int LengthAt = 4;
    private const int MacAt = 8;
    private const int AddressAt = 16;
    private const int TypeAt = 20;
    private const int Dynamic = 3;
    private const int Static = 4;

    [SupportedOSPlatform("windows")]
    public static Dictionary<string, string> Read()
    {
        var size = 0;
        _ = GetIpNetTable(IntPtr.Zero, ref size, false);
        if (size <= 0)
        {
            return [];
        }

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpNetTable(buffer, ref size, false) != 0)
            {
                return [];
            }
            var table = new byte[size];
            Marshal.Copy(buffer, table, 0, size);
            return Read(table);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>only the rows with a real card's MAC</summary>
    public static Dictionary<string, string> Read(byte[] table)
    {
        var macs = new Dictionary<string, string>();
        if (table.Length < 4)
        {
            return macs;
        }

        var count = Math.Min(BinaryPrimitives.ReadInt32LittleEndian(table), (table.Length - 4) / RowSize);
        for (var i = 0; i < count; i++)
        {
            var row = table.AsSpan(4 + i * RowSize, RowSize);
            var length = BinaryPrimitives.ReadInt32LittleEndian(row[LengthAt..]);
            var type = BinaryPrimitives.ReadInt32LittleEndian(row[TypeAt..]);
            var mac = row.Slice(MacAt, 6).ToArray();
            if (length == 6 && (type is Dynamic or Static) && IsCard(mac))
            {
                macs[new IPAddress(row.Slice(AddressAt, 4)).ToString()] = WakeOnLan.Text(mac);
            }
        }
        return macs;
    }

    // an odd first byte is a group address, broadcast too
    private static bool IsCard(byte[] mac) => mac.Any(part => part != 0) && (mac[0] & 1) == 0;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order);
}
