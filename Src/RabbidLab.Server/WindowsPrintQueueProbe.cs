using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RabbidLab.Server;

/// <summary>a print server's spooler over the network</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintQueueProbe : IPrintQueueProbe
{
    private const uint PrinterAccessAdminister = 0x4;
    private const uint PrinterAccessUse = 0x8;
    private const int AccessDenied = 5;
    private const int InvalidParameter = 87;
    private const uint MostJobs = 500;

    // JOB_STATUS bits, worst first. A job can have a few at once
    private static readonly (uint Bits, string State)[] States =
    [
        (0x40, "Out of paper"),
        (0x20, "Offline"),
        (0x602, "Error"),
        (0x4, "Cancelling"),
        (0x1, "Paused"),
        (0x10, "Printing"),
        (0x8, "Spooling"),
        (0x1080, "Printed"),
    ];

    public (List<PrintJob> Jobs, string? Problem) Read(string share)
    {
        try
        {
            return (WithPrinter(share, PrinterAccessUse, ReadJobs), null);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == AccessDenied)
        {
            return ([], $"Access denied. {Environment.MachineName} cannot read the queue on {share}.");
        }
        catch (Win32Exception e)
        {
            return ([], $"Could not read the queue: {e.Message}");
        }
    }

    public Dictionary<int, string?> ChangeJobs(
        string share, IReadOnlyList<int> ids, string action, (string Username, string Password) login)
    {
        // JOB_CONTROL values
        var command = action switch
        {
            "pause" => 1u,
            "resume" => 2u,
            "restart" => 4u,
            _ => 5u, // delete
        };

        var results = new Dictionary<int, string?>();
        var problem = SignedIn(share, login, () => WithPrinter(share, PrinterAccessUse, printer =>
        {
            foreach (var id in ids)
            {
                var worked = SetJob(printer, (uint) id, 0, IntPtr.Zero, command);
                results[id] = worked ? null : Explain(Marshal.GetLastWin32Error(), login.Username, share, "Manage documents");
            }
            return (string?) null;
        }));

        // never got to the queue, so that's the answer for all of them
        return problem is null ? results : ids.ToDictionary(id => id, _ => (string?) problem);
    }

    public string? ChangePrinter(string share, string action, (string Username, string Password) login)
    {
        // PRINTER_CONTROL values
        var command = action switch
        {
            "pause" => 1u,
            "resume" => 2u,
            _ => 3u, // purge
        };

        return SignedIn(share, login, () => WithPrinter(share, PrinterAccessAdminister, printer =>
        {
            var worked = SetPrinter(printer, 0, IntPtr.Zero, command);
            return worked ? null : Explain(Marshal.GetLastWin32Error(), login.Username, share, "Manage this printer");
        }));
    }

    public static string State(uint status)
    {
        foreach (var (bits, state) in States)
        {
            if ((status & bits) != 0)
            {
                return state;
            }
        }
        return "Queued";
    }

    private static string? SignedIn(string share, (string Username, string Password) login, Func<string?> work)
    {
        try
        {
            var refused = $"Windows could not sign in as {login.Username} to reach {share}.";
            return NetworkLogon.Run(login.Username, login.Password, work, refused);
        }
        catch (Win32Exception e)
        {
            return Explain(e.NativeErrorCode, login.Username, share, "Manage documents");
        }
        catch (ToolProblem e)
        {
            return e.Message;
        }
    }

    private static string Explain(int code, string user, string share, string permission) => code switch
    {
        AccessDenied => $"Access denied. Give {user} the {permission} permission on {share} (printer properties, Security tab).",
        InvalidParameter => "That job is no longer in the queue.",
        _ => new Win32Exception(code).Message,
    };

    private static T WithPrinter<T>(string share, uint access, Func<IntPtr, T> work)
    {
        var defaults = new PrinterDefaults { DesiredAccess = access };
        if (!OpenPrinter(share, out var printer, ref defaults))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        try
        {
            return work(printer);
        }
        finally
        {
            ClosePrinter(printer);
        }
    }

    private static List<PrintJob> ReadJobs(IntPtr printer)
    {
        // the first call only says how much room it needs
        EnumJobs(printer, 0, MostJobs, 1, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0)
        {
            return [];
        }

        var buffer = Marshal.AllocHGlobal((int) needed);
        try
        {
            if (!EnumJobs(printer, 0, MostJobs, 1, buffer, needed, out _, out var count))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var size = Marshal.SizeOf<JobInfo1>();
            var jobs = new List<PrintJob>();
            for (var i = 0; i < count; i++)
            {
                jobs.Add(ToJob(Marshal.PtrToStructure<JobInfo1>(buffer + (i * size))));
            }
            return jobs;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static PrintJob ToJob(JobInfo1 info) => new(
        (int) info.JobId,
        Marshal.PtrToStringUni(info.Document) ?? "",
        Marshal.PtrToStringUni(info.UserName),
        Marshal.PtrToStringUni(info.MachineName)?.TrimStart('\\'),
        State(info.Status),
        (int) info.TotalPages,
        (int) info.PagesPrinted,
        ToTime(info.Submitted),
        (int) info.Position);

    // all zeros when the server doesn't say
    private static DateTime? ToTime(SystemTime time)
    {
        if (time.Year <= 1600)
        {
            return null;
        }
        return new DateTime(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second, DateTimeKind.Utc);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterDefaults
    {
        public IntPtr Datatype, DevMode;
        public uint DesiredAccess;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobInfo1
    {
        public uint JobId;
        public IntPtr PrinterName, MachineName, UserName, Document, Datatype, StatusText;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        public SystemTime Submitted;
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, ref PrinterDefaults defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClosePrinter(IntPtr handle);

    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumJobs(
        IntPtr handle,
        uint first,
        uint count,
        uint level,
        IntPtr buffer,
        uint size,
        out uint needed,
        out uint returned);

    [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetJob(IntPtr handle, uint id, uint level, IntPtr job, uint command);

    [DllImport("winspool.drv", EntryPoint = "SetPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetPrinter(IntPtr handle, uint level, IntPtr printer, uint command);
}
