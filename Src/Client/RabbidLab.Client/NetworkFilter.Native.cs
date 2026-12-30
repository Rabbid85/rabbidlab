using System;
using System.Runtime.InteropServices;

namespace RabbidLab.Client;

/// <summary>fwpuclnt.dll, everything as in fwpmtypes.h</summary>
internal static partial class NetworkFilter
{
    private const uint WindowsSignIn = 10;
    private const uint Persistent = 1;
    private const uint AccessDenied = 5;

    private const uint NoRule = 0x80320003;
    private const uint NoProvider = 0x80320005;
    private const uint NoLayer = 0x80320007;
    private const uint NotFound = 0x80320008;
    private const uint Exists = 0x80320009;

    private const uint Equal = 0;
    private const uint AllSet = 6;

    private const uint Number8 = 1;
    private const uint Number16 = 2;
    private const uint Number32 = 3;
    private const uint Bytes = 12;

    private const uint Block = 0x1001;
    private const uint Permit = 0x1002;

    private static readonly IntPtr Loopback = (IntPtr) 1;

    private static readonly Guid ConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    private static readonly Guid ConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    private static readonly Guid AcceptV4 = new("e1cd9fe7-f4b5-4273-96c0-592e487b8650");
    private static readonly Guid AcceptV6 = new("a3b42c97-9f04-4672-b87e-cee9c483257f");

    private static readonly Guid Program = new("d78e1e87-8644-4ea5-9437-d809ecefc971");
    private static readonly Guid Flags = new("632ce23b-5167-435c-86d7-e903684aa80c");
    private static readonly Guid IpProtocol = new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
    private static readonly Guid RemotePort = new("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    private static readonly Guid LocalPort = new("0c1ba1af-5765-453f-af22-a8f791ac775b");

    // Value and Blob have to be structs, as plain fields everything after them moves 4 bytes
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Value
    {
        public readonly uint Kind;
        public readonly IntPtr Content;

        /// <summary>content is a small number, or where something bigger is</summary>
        public Value(uint kind, IntPtr content)
        {
            Kind = kind;
            Content = content;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public uint Size;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Condition
    {
        public readonly Guid Field;
        public readonly uint Match;
        public readonly Value Value;

        public Condition(Guid field, uint match, uint kind, IntPtr content)
        {
            Field = field;
            Match = match;
            Value = new Value(kind, content);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProviderData
    {
        public Guid Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        public uint Flags;
        public Blob Data;
        public IntPtr ServiceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SubLayerData
    {
        public Guid Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        public uint Flags;
        public IntPtr Provider;
        public Blob Data;
        public ushort Weight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Filter
    {
        public Guid Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        public uint Flags;
        public IntPtr Provider;
        public Blob Data;
        public Guid Layer;
        public Guid SubLayer;
        public Value Weight;
        public uint ConditionCount;
        public IntPtr Conditions;
        public uint Action;
        public Guid ActionKey;

        // a guid in there, but lined up like a number
        public ulong ContextStart;
        public ulong ContextEnd;
        public IntPtr Reserved;
        public ulong Id;
        public Value EffectiveWeight;
    }

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmEngineOpen0(string? server, uint signIn, IntPtr identity, IntPtr session, out IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmEngineClose0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmTransactionCommit0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmTransactionAbort0(IntPtr engine);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmProviderAdd0(IntPtr engine, ref ProviderData provider, IntPtr security);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmProviderDeleteByKey0(IntPtr engine, ref Guid key);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmSubLayerAdd0(IntPtr engine, ref SubLayerData layer, IntPtr security);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmSubLayerGetByKey0(IntPtr engine, ref Guid key, out IntPtr layer);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter filter, IntPtr security, out ulong id);

    [DllImport("fwpuclnt.dll")]
    private static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmGetAppIdFromFileName0(string file, out IntPtr appId);

    [DllImport("fwpuclnt.dll")]
    private static extern void FwpmFreeMemory0(ref IntPtr memory);
}
