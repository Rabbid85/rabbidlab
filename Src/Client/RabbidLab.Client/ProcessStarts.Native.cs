using System;
using System.Runtime.InteropServices;

namespace RabbidLab.Client;

// everything as in evntrace.h and evntcons.h
internal sealed partial class ProcessStarts
{
    private const int AlreadyExists = 183;
    private const uint StopCode = 1;

    private const uint RealTime = 0x00000100;
    private const uint FromKernel = 0x02000000;
    private const uint OneBufferForAll = 0x10000000;
    private const uint AsEventRecord = 0x10000000;
    private const uint IsWnode = 0x00020000;
    private const uint ClockCounter = 1;

    // in KB and seconds
    private const uint BufferSize = 64;
    private const uint FlushEvery = 1;

    private const uint ProcessEvents = 1;
    private const byte Started = 1;
    private const ushort Is64Bit = 0x40;
    private static readonly Guid KernelProcess = new("3d6fa8d0-fe05-11d0-9dda-00c04fd7ba7c");

    private delegate void EventCallback(ref EventRecord happened);

    /// <summary>Windows writes the session's name behind the structure</summary>
    private sealed class SessionProperties : IDisposable
    {
        private const int RoomForNames = 1024;

        public SessionProperties()
        {
            var size = Marshal.SizeOf<TraceProperties>();
            Address = Marshal.AllocHGlobal(size + RoomForNames);
            Marshal.Copy(new byte[size + RoomForNames], 0, Address, size + RoomForNames);
            var properties = new TraceProperties
            {
                WholeSize = (uint) (size + RoomForNames),
                Clock = ClockCounter,
                Flags = IsWnode,
                BufferSize = BufferSize,
                Mode = RealTime | FromKernel | OneBufferForAll,
                FlushTimer = FlushEvery,
                EnableFlags = ProcessEvents,
                NameOffset = (uint) size,
            };
            Marshal.StructureToPtr(properties, Address, false);
        }

        public IntPtr Address { get; }

        public void Dispose() => Marshal.FreeHGlobal(Address);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TraceProperties
    {
        public uint WholeSize;
        public uint ProviderId;
        public ulong History;
        public long TimeStamp;
        public Guid Id;
        public uint Clock;
        public uint Flags;
        public uint BufferSize;
        public uint LeastBuffers;
        public uint MostBuffers;
        public uint MostFileSize;
        public uint Mode;
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint Buffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public IntPtr Thread;
        public uint FileOffset;
        public uint NameOffset;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LogFile
    {
        public string? FileName;
        public string? LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint Mode;
        public OldEvent Current;
        public LogHeader Header;
        public IntPtr BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public EventCallback? Callback;
        public uint IsKernelTrace;
        public IntPtr Context;
    }

    // Windows fills these two in, only their size matters here
    [StructLayout(LayoutKind.Sequential)]
    private struct OldEvent
    {
        public long Header1;
        public long Header2;
        public long Header3;
        public long Header4;
        public long Header5;
        public long Header6;
        public uint Instance;
        public uint ParentInstance;
        public Guid Parent;
        public IntPtr Data;
        public uint DataLength;
        public uint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LogHeader
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint Processors;
        public long EndTime;
        public uint TimerResolution;
        public uint MostFileSize;
        public uint Mode;
        public uint BuffersWritten;
        public Guid Id;
        public IntPtr LoggerName;
        public IntPtr FileName;
        public TimeZone Zone;
        public long BootTime;
        public long Frequency;
        public long StartTime;
        public uint Reserved;
        public uint BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential, Size = 172)]
    private struct TimeZone
    {
        public int Bias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventRecord
    {
        public ushort Size;
        public ushort HeaderType;
        public ushort Flags;
        public ushort Property;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid Provider;
        public ushort Id;
        public byte Version;
        public byte Channel;
        public byte Level;
        public byte Opcode;
        public ushort Task;
        public ulong Keyword;
        public ulong ProcessorTime;
        public Guid Activity;
        public uint Buffer;
        public ushort ExtendedCount;
        public ushort DataLength;
        public IntPtr Extended;
        public IntPtr Data;
        public IntPtr Context;
    }

    [DllImport("advapi32.dll", EntryPoint = "StartTraceW", CharSet = CharSet.Unicode)]
    private static extern int StartTrace(out ulong session, string name, IntPtr properties);

    [DllImport("advapi32.dll", EntryPoint = "ControlTraceW", CharSet = CharSet.Unicode)]
    private static extern int ControlTrace(ulong session, string name, IntPtr properties, uint code);

    [DllImport("advapi32.dll", EntryPoint = "OpenTraceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ulong OpenTrace(ref LogFile log);

    [DllImport("advapi32.dll")]
    private static extern int ProcessTrace(ulong[] sources, uint count, IntPtr from, IntPtr to);

    [DllImport("advapi32.dll")]
    private static extern int CloseTrace(ulong source);
}
