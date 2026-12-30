using System.ComponentModel;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RabbidLab.Server;

/// <summary>asks a Windows server over SMB, as the computer account</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintServerProbe : IPrintServerProbe
{
    private const int SmbPort = 445;
    private const int AccessDenied = 5;
    private const int InsufficientBuffer = 122;
    private const uint PrintersOfName = 0x8;
    private const uint OnlyShared = 0x20;
    private const uint AttributeShared = 0x8;
    private const uint AttributePublished = 0x2000;
    private const uint ShareTypeMask = 0x0FFFFFFF;
    private const uint PrintQueueShare = 1;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(1500);

    public PrintServerAnswer Ask(AdServer server)
    {
        if (ConnectProblem(server.Host) is { } problem)
        {
            return new([], problem);
        }

        List<(string Name, string? Remark)> shares;
        try
        {
            shares = PrintShares(server.Host);
        }
        catch (Win32Exception e)
        {
            return new([], e.NativeErrorCode == AccessDenied
                ? $"Access denied. {Environment.MachineName} cannot list the shares on this server."
                : $"Could not list shares: {e.Message}");
        }

        return shares.Count == 0 ? new([]) : new(PrintersOrShares(server, shares));
    }

    /// <summary>what the server's spooler lists</summary>
    public static List<SharedPrinter> Printers(AdServer server, bool shared)
    {
        var flags = shared ? PrintersOfName | OnlyShared : PrintersOfName;
        var target = $@"\\{server.Host}";

        // asked without a buffer first, to hear how big it has to be
        if (!EnumPrinters(flags, target, 2, IntPtr.Zero, 0, out var needed, out _))
        {
            ThrowUnlessTooSmall();
        }

        // again when somebody added a printer between the two calls
        for (var attempt = 0; attempt < 3 && needed > 0; attempt++)
        {
            var buffer = Marshal.AllocHGlobal((int) needed);
            try
            {
                if (EnumPrinters(flags, target, 2, buffer, needed, out needed, out var count))
                {
                    var printers = ReadAll<PrinterInfo2>(buffer, (int) count);
                    return [.. printers.Select(info => ToPrinter(server, info, shared)).OfType<SharedPrinter>()];
                }

                ThrowUnlessTooSmall();
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return [];
    }

    /// <summary>name and comment of each printer share</summary>
    public static List<(string Name, string? Remark)> PrintShares(string host)
    {
        var resume = 0;
        var code = NetShareEnum($@"\\{host}", 1, out var buffer, -1, out var count, out _, ref resume);
        if (code != 0)
        {
            throw new Win32Exception(code);
        }

        try
        {
            var shares = new List<(string, string?)>();
            foreach (var info in ReadAll<ShareInfo1>(buffer, count))
            {
                if ((info.Type & ShareTypeMask) == PrintQueueShare && Text(info.Name) is { } name)
                {
                    shares.Add((name, Marshal.PtrToStringUni(info.Remark)));
                }
            }

            return shares;
        }
        finally
        {
            _ = NetApiBufferFree(buffer);
        }
    }

    // Windows itself waits half a minute for a server that's off
    private static string? ConnectProblem(string host)
    {
        const string noResponse = "No response on port 445 (File and Printer Sharing).";
        try
        {
            using var tcp = new TcpClient();
            return tcp.ConnectAsync(host, SmbPort).Wait(ConnectTimeout) ? null : noResponse;
        }
        catch (Exception e) when (e is AggregateException or SocketException)
        {
            var isUnknownName = e.GetBaseException() is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData };
            return isUnknownName ? "Host name not found in DNS." : noResponse;
        }
    }

    // the spooler can be off or closed for remote calls, then the shares still have names and comments
    private static List<SharedPrinter> PrintersOrShares(AdServer server, List<(string Name, string? Remark)> shares)
    {
        List<SharedPrinter> printers;
        try
        {
            printers = Printers(server, shared: true);
        }
        catch (Win32Exception)
        {
            printers = [];
        }

        foreach (var (name, remark) in shares)
        {
            if (printers.Exists(printer => printer.Share.EndsWith($@"\{name}", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            printers.Add(new SharedPrinter(
                name,
                server.Name,
                $@"\\{server.Host}\{name}",
                Driver: null,
                Location: null,
                Description: string.IsNullOrEmpty(remark) ? null : remark,
                Port: null,
                Published: false));
        }

        return printers;
    }

    private static SharedPrinter? ToPrinter(AdServer server, PrinterInfo2 info, bool onlyShared)
    {
        var name = WithoutServer(Text(info.PrinterName) ?? "");
        var share = Text(info.ShareName);
        var isShared = (info.Attributes & AttributeShared) != 0 && share is not null;
        if (name.Length == 0 || (onlyShared && !isShared))
        {
            return null;
        }

        var port = Text(info.PortName);
        return new SharedPrinter(
            name,
            server.Name,
            $@"\\{server.Host}\{share ?? name}",
            Text(info.DriverName),
            Text(info.Location),
            Text(info.Comment),
            port,
            (info.Attributes & AttributePublished) != 0,
            PrintServers.IpIn(port),
            PrintServers.QueueStatus(info.Status, info.Attributes),
            (int) info.Jobs);
    }

    // another server's printers come as \\server\name
    private static string WithoutServer(string name)
    {
        var end = name.StartsWith(@"\\", StringComparison.Ordinal) ? name.IndexOf('\\', 2) : -1;
        return end > 0 ? name[(end + 1)..] : name;
    }

    private static List<T> ReadAll<T>(IntPtr buffer, int count) where T : struct
    {
        var size = Marshal.SizeOf<T>();
        return [.. Enumerable.Range(0, count).Select(index => Marshal.PtrToStructure<T>(buffer + (index * size)))];
    }

    private static string? Text(IntPtr pointer)
    {
        var text = Marshal.PtrToStringUni(pointer);
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static void ThrowUnlessTooSmall()
    {
        var error = Marshal.GetLastWin32Error();
        if (error != InsufficientBuffer)
        {
            throw new Win32Exception(error);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo2
    {
        public IntPtr ServerName;
        public IntPtr PrinterName;
        public IntPtr ShareName;
        public IntPtr PortName;
        public IntPtr DriverName;
        public IntPtr Comment;
        public IntPtr Location;
        public IntPtr DevMode;
        public IntPtr SepFile;
        public IntPtr PrintProcessor;
        public IntPtr Datatype;
        public IntPtr Parameters;
        public IntPtr SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint Jobs;
        public uint AveragePpm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShareInfo1
    {
        public IntPtr Name;
        public uint Type;
        public IntPtr Remark;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr buffer, uint size, out uint needed, out uint returned);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string server, int level, out IntPtr buffer, int preferred, out int read, out int total, ref int resume);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);
}
