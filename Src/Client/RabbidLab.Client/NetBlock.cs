using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>
/// Cuts this computer off from the network and the internet, and opens it again. The block is a set of this client's own
/// rules in Windows' filtering platform (no driver): everything in and out is blocked except this client's own
/// connections (so it still reaches its server, takes orders and can be unblocked), name lookups and getting an address.
/// Windows keeps the rules through a restart and while the client is stopped. The way back: the server, this computer's
/// uninstall code typed here, or, after a day without the server, an administrator of this computer.
/// </summary>
internal static class NetBlock
{
    /// <summary>How long without the server before an administrator of this computer may unblock it without the code.</summary>
    public static readonly TimeSpan AdminAfter = TimeSpan.FromHours(24);

    public const string ByCode = "code";
    public const string ByAdmin = "admin";

    private static readonly Guid Provider = new("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e10");
    private static readonly Guid SubLayer = new("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e11");
    private const int MostRules = 64; // more keys than rules: an older client's rules are taken away too
    private static readonly object Gate = new();

    private static Guid RuleKey(int n) => new(0xb0b2a6f4, 0x52c1, 0x4d0e, 0x9c, 0x7e, 0x5a, 0x1f, 0x3c, 0x8d, 0x7f, (byte) n);

    // --- Orders from the server ------------------------------------------------------------------------------------------

    public static bool Is(AccountOrder order) => order.Action is AccountOrder.NetBlock or AccountOrder.NetUnblock;

    public static AccountAnswer Do(AccountOrder order)
    {
        var problem = order.Action == AccountOrder.NetBlock ? Block(order.Name ?? "") : Unblock(null);
        return problem is null ? new AccountAnswer { Id = order.Id, Ok = true } : AccountAnswer.Failed(order.Id, $"{Machine.Name}: {problem}");
    }

    /// <summary>
    /// A watched program whose entry says so was seen (Watch): this computer blocks its own network at once and tells the
    /// server with the sighting. Never a domain controller: the computers that sign in through it would be cut off with it.
    /// </summary>
    public static bool BySighting(string program)
    {
        if (Machine.DomainController || Blocked)
        {
            return false;
        }
        if (Block($"{program} was seen on this computer.") is { } problem)
        {
            Problems.Note("network block", problem);
            return false;
        }
        Journal.Write($"This computer's network was blocked by the Rabbid Lab client: {program}, a program on its server's watch list, was seen.");
        Changed();
        return true;
    }

    /// <summary>The uninstall lock let go after its days without the server (Removal): the block goes with it.</summary>
    public static void LetGo()
    {
        if (Blocked && Unblock("offline") is null)
        {
            Journal.Write("This computer's network was unblocked by the Rabbid Lab client: it has gone too long without its server, and uninstalling the client is allowed again.");
            Changed();
        }
    }

    /// <summary>The server's order was done and answered: written down, and the tray icon is told.</summary>
    public static void Ordered(bool blocked)
    {
        Journal.Write(blocked ? "The Rabbid Lab server blocked this computer's network." : "The Rabbid Lab server unblocked this computer's network.");
        Changed();
    }

    // --- The server's wish, at each check-in ------------------------------------------------------------------------------

    private static int changed; // a block came or went: the service checks in again at once, so the server hears

    /// <summary>Whether a block came or went since this was last asked.</summary>
    public static bool TakeChanged() => System.Threading.Interlocked.Exchange(ref changed, 0) == 1;

    /// <summary>
    /// After a check-in the server answered: what it wants (null from a server that knows nothing of blocking), done here.
    /// The check-in itself told the server of an unblock made at this computer, so that is forgotten.
    /// </summary>
    public static void Follow(bool? want, string? why)
    {
        try
        {
            if (Opened is not null)
            {
                Told();
            }
            if (want is not { } wanted || wanted == Blocked)
            {
                return;
            }
            var problem = wanted ? Block(why ?? "") : Unblock(null);
            if (problem is not null)
            {
                Problems.Note("network block", problem);
                return;
            }
            Journal.Write(wanted ? "The Rabbid Lab server blocked this computer's network." : "The Rabbid Lab server unblocked this computer's network.");
            Changed();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            // --check-in by someone who isn't an administrator changes nothing.
        }
    }

    // A block came or went: the tray icon reads it from the status at once, and the service checks in again.
    private static void Changed()
    {
        System.Threading.Interlocked.Exchange(ref changed, 1);
        try
        {
            Status.Read()?.Save();
        }
        catch (System.IO.IOException)
        {
            // Written at the next round.
        }
        Pipe.Nudge();
    }

    /// <summary>What the status says of it, for the tray icon and the window (Status.Save).</summary>
    public static void Fill(Status status)
    {
        status.Blocked = Blocked;
        status.BlockedSince = status.Blocked ? Since : null;
        status.AdminUnblock = status.Blocked && AdminMay;
    }

    // --- The ways back at this computer (asked through the pipe by whoever is signed in) ---------------------------------

    private static int wrong; // wrong codes in a row
    private static DateTime notBefore = DateTime.MinValue;

    /// <summary>Unblock with a code: this computer's uninstall code, checked here without the server. Five wrong ones, and a minute's wait.</summary>
    public static PipeAnswer WithCode(string? typed, string? who)
    {
        lock (Gate)
        {
            if (DateTime.UtcNow < notBefore)
            {
                return new PipeAnswer { Error = "Too many incorrect codes. Wait a minute and try again." };
            }
            if (Removal.CodeCheck is not { } check)
            {
                return new PipeAnswer { Error = "This computer does not have a code yet. Contact your IT team." };
            }
            if (!UninstallCode.Matches(typed, check))
            {
                if (++wrong >= 5)
                {
                    (wrong, notBefore) = (0, DateTime.UtcNow.AddMinutes(1));
                }
                return new PipeAnswer { Error = "The code is incorrect. Check it and try again." };
            }
            wrong = 0;
        }
        return Opening(ByCode, $"This computer's network was unblocked with its code by {who ?? "someone signed in"}.");
    }

    /// <summary>Unblock as an administrator: only by one (Windows has asked them), and only after a day without the server.</summary>
    public static PipeAnswer AsAdmin(bool administrator, string? who)
    {
        if (!administrator)
        {
            return new PipeAnswer { Error = "Only an administrator of this computer can do this." };
        }
        if (!AdminMay)
        {
            return new PipeAnswer { Error = "This computer has reached your IT team's server in the last day, so it is unblocked by them or with its code." };
        }
        return Opening(ByAdmin, $"This computer's network was unblocked by {who ?? "an administrator"}, an administrator of this computer, after a day without its server.");
    }

    private static PipeAnswer Opening(string how, string journal)
    {
        if (!Blocked)
        {
            return new PipeAnswer { Ok = true };
        }
        if (Unblock(how) is { } problem)
        {
            return new PipeAnswer { Error = problem };
        }
        Journal.Write(journal);
        Changed();
        return new PipeAnswer { Ok = true };
    }

    // --- What is so now ------------------------------------------------------------------------------------------------

    /// <summary>Whether the block is in place, as Windows has it: the rules themselves, not a note of them.</summary>
    public static bool Blocked
    {
        get
        {
            try
            {
                lock (Gate)
                {
                    if (FwpmEngineOpen0(null, Winnt, IntPtr.Zero, IntPtr.Zero, out var engine) != 0)
                    {
                        return Since is not null; // Windows won't say: what was written down
                    }
                    try
                    {
                        var key = SubLayer;
                        if (FwpmSubLayerGetByKey0(engine, ref key, out var found) != 0)
                        {
                            return false;
                        }
                        FwpmFreeMemory0(ref found);
                        return true;
                    }
                    finally
                    {
                        FwpmEngineClose0(engine);
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
    }

    /// <summary>When it was blocked, and why (what the server said, or the watched program that set it off).</summary>
    public static DateTime? Since => Removal.Parse(Text("NetworkBlocked"));
    public static string? Why => Text("NetworkBlockedWhy");

    /// <summary>It was unblocked at this computer and the server hasn't heard yet: "code" or "admin", and when.</summary>
    public static (string How, string At)? Opened => Text("NetworkOpened") is { } t && t.Split('|') is { Length: 2 } p ? (p[0], p[1]) : null;

    /// <summary>The server has heard: forgotten.</summary>
    public static void Told() => Write(k => k.DeleteValue("NetworkOpened", throwOnMissingValue: false));

    /// <summary>A day without the server, while blocked: an administrator of this computer may unblock it.</summary>
    public static bool AdminMay => Removal.Parse(Text("LastContact")) is not { } last || DateTime.UtcNow - last >= AdminAfter;

    // --- Blocking and unblocking --------------------------------------------------------------------------------------

    /// <summary>Puts the block in place; why not, or null when it is. Asked again while blocked, the rules are made afresh.</summary>
    public static string? Block(string why, bool passing = false)
    {
        try
        {
            lock (Gate)
            {
                var problem = Engine(passing, engine =>
                {
                    if (!passing)
                    {
                        Clear(engine);
                    }
                    AddOwn(engine, !passing);
                    AddRules(engine, !passing);
                });
                if (problem is null && !passing)
                {
                    Write(k =>
                    {
                        if (k.GetValue("NetworkBlocked") is not string)
                        {
                            k.SetValue("NetworkBlocked", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
                        }
                        k.SetValue("NetworkBlockedWhy", why.Length > 200 ? why.Substring(0, 200) : why, RegistryValueKind.String);
                        k.DeleteValue("NetworkOpened", throwOnMissingValue: false);
                    });
                }
                return problem;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return $"The network could not be blocked: {e.Message}";
        }
    }

    /// <summary>Takes the block away; why not, or null when it is gone. how: code or admin when it was done at this computer, for the server to hear.</summary>
    public static string? Unblock(string? how)
    {
        try
        {
            lock (Gate)
            {
                var problem = Engine(false, Clear);
                if (problem is null)
                {
                    Write(k =>
                    {
                        var was = k.GetValue("NetworkBlocked") is string;
                        k.DeleteValue("NetworkBlocked", throwOnMissingValue: false);
                        k.DeleteValue("NetworkBlockedWhy", throwOnMissingValue: false);
                        if (how is not null && was)
                        {
                            k.SetValue("NetworkOpened", $"{how}|{DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)}", RegistryValueKind.String);
                        }
                    });
                }
                return problem;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return $"The network could not be unblocked: {e.Message}";
        }
    }

    // Opens Windows' filtering engine and does the work in one transaction: all of it, or none. passing: the rules live
    // only as long as this process (a trial), and are not kept by Windows.
    private static IntPtr passingEngine; // held open for a trial: closing it takes its rules away

    private static string? Engine(bool passing, Action<IntPtr> work)
    {
        IntPtr engine;
        uint opened;
        if (passing)
        {
            var session = new Session { Flags = 1, Name = "Rabbid Lab Client trial", Description = "" };
            opened = FwpmEngineOpen0(null, Winnt, IntPtr.Zero, ref session, out engine);
        }
        else
        {
            opened = FwpmEngineOpen0(null, Winnt, IntPtr.Zero, IntPtr.Zero, out engine);
        }
        if (opened != 0)
        {
            return $"Windows' filtering engine could not be opened ({Said(opened)}).";
        }
        try
        {
            if (FwpmTransactionBegin0(engine, 0) is var began && began != 0)
            {
                return $"Windows' filtering engine is busy ({Said(began)}).";
            }
            try
            {
                work(engine);
            }
            catch (Win32Exception e)
            {
                FwpmTransactionAbort0(engine);
                return e.Message;
            }
            var done = FwpmTransactionCommit0(engine);
            if (done != 0)
            {
                return $"Windows did not keep the change ({Said(done)}).";
            }
            if (passing)
            {
                passingEngine = engine;
                engine = IntPtr.Zero;
            }
            return null;
        }
        finally
        {
            if (engine != IntPtr.Zero)
            {
                FwpmEngineClose0(engine);
            }
        }
    }

    /// <summary>Ends a trial: its rules go with it.</summary>
    public static void EndPassing()
    {
        if (passingEngine != IntPtr.Zero)
        {
            FwpmEngineClose0(passingEngine);
            passingEngine = IntPtr.Zero;
        }
    }

    // Every rule this client ever made, then where they lived and whose they were. One that isn't there is no error.
    private static void Clear(IntPtr engine)
    {
        for (var n = 0; n < MostRules; n++)
        {
            var key = RuleKey(n);
            Must(FwpmFilterDeleteByKey0(engine, ref key), "remove a rule", NoRule, NotFound);
        }
        var (layer, provider) = (SubLayer, Provider);
        Must(FwpmSubLayerDeleteByKey0(engine, ref layer), "remove the rules' layer", NoLayer, NotFound);
        Must(FwpmProviderDeleteByKey0(engine, ref provider), "remove the rules' owner", NoProvider, NotFound);
    }

    private static void AddOwn(IntPtr engine, bool kept)
    {
        var provider = new ProviderData { Key = Provider, Name = "Rabbid Lab Client", Description = "Rules of the Rabbid Lab client.", Flags = kept ? 1u : 0u };
        Must(FwpmProviderAdd0(engine, ref provider, IntPtr.Zero), "add the rules' owner", Exists);
        var owner = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.StructureToPtr(Provider, owner, false);
            var layer = new SubLayerData { Key = SubLayer, Name = "Rabbid Lab Client network block", Description = "Blocks this computer's network while its IT team has blocked it.", Flags = kept ? 1u : 0u, Provider = owner, Weight = 0xFFFF };
            Must(FwpmSubLayerAdd0(engine, ref layer, IntPtr.Zero), "add the rules' layer", Exists);
        }
        finally
        {
            Marshal.FreeHGlobal(owner);
        }
    }

    // One condition of a rule: the field, how it is compared, the kind of value, and the value.
    private readonly struct When
    {
        public readonly Guid Field;
        public readonly uint Match;
        public readonly uint Kind;
        public readonly long Value;

        public When(Guid field, uint match, uint kind, long value)
        {
            (Field, Match, Kind, Value) = (field, match, kind, value);
        }
    }

    private static When Loopback => new(Flags, AllSet, Uint32, 1);
    private static When Protocol(byte p) => new(IpProtocol, Equal, Uint8, p);
    private static When Remote(ushort port) => new(RemotePort, Equal, Uint16, port);
    private static When Local(ushort port) => new(LocalPort, Equal, Uint16, port);

    private const byte Tcp = 6, Udp = 17, Icmp6 = 58;

    private static void AddRules(IntPtr engine, bool kept)
    {
        var n = 0;
        // This client's own program, by its file: its connections go through whatever the server's address becomes.
        Must(FwpmGetAppIdFromFileName0(System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName, out var app), "name this client to Windows");
        try
        {
            foreach (var (layer, six, inward) in new[] { (ConnectV4, false, false), (ConnectV6, true, false), (AcceptV4, false, true), (AcceptV6, true, true) })
            {
                var name = $"{(inward ? "In" : "Out")}, IPv{(six ? 6 : 4)}";
                Add(engine, kept, n++, layer, false, $"Block ({name})", IntPtr.Zero);
                Add(engine, kept, n++, layer, true, $"This computer to itself ({name})", IntPtr.Zero, Loopback);
                Add(engine, kept, n++, layer, true, $"The Rabbid Lab client ({name})", app);
                if (!inward)
                {
                    // Names looked up, and an address asked for.
                    Add(engine, kept, n++, layer, true, $"Name lookups ({name})", IntPtr.Zero, Protocol(Udp), Remote(53));
                    Add(engine, kept, n++, layer, true, $"Name lookups over TCP ({name})", IntPtr.Zero, Protocol(Tcp), Remote(53));
                    Add(engine, kept, n++, layer, true, $"Getting an address ({name})", IntPtr.Zero, Protocol(Udp), Remote(six ? (ushort) 547 : (ushort) 67));
                }
                else
                {
                    Add(engine, kept, n++, layer, true, $"Getting an address ({name})", IntPtr.Zero, Protocol(Udp), Local(six ? (ushort) 546 : (ushort) 68));
                }
                if (six)
                {
                    // IPv6 finds its neighbours and its router with these; without them it has no network at all.
                    Add(engine, kept, n++, layer, true, $"IPv6's own messages ({name})", IntPtr.Zero, Protocol(Icmp6));
                }
            }
        }
        finally
        {
            FwpmFreeMemory0(ref app);
        }
    }

    private static void Add(IntPtr engine, bool kept, int n, Guid layer, bool permit, string name, IntPtr app, params When[] when)
    {
        var count = when.Length + (app != IntPtr.Zero ? 1 : 0);
        var size = Marshal.SizeOf<Condition>();
        var conditions = count == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(size * count);
        var owner = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.StructureToPtr(Provider, owner, false);
            for (var i = 0; i < when.Length; i++)
            {
                Marshal.StructureToPtr(new Condition { Field = when[i].Field, Match = when[i].Match, Value = new Value(when[i].Kind, new IntPtr(when[i].Value)) }, conditions + i * size, false);
            }
            if (app != IntPtr.Zero)
            {
                Marshal.StructureToPtr(new Condition { Field = AppId, Match = Equal, Value = new Value(Blob, app) }, conditions + when.Length * size, false);
            }
            var filter = new Filter
            {
                Key = RuleKey(n), Name = "Rabbid Lab Client: " + name, Description = "", Flags = kept ? 1u : 0u, Provider = owner, Layer = layer, SubLayer = SubLayer,
                Weight = new Value(Uint8, new IntPtr(permit ? 10 : 1)), Conditions = (uint) count, Condition = conditions, Action = permit ? Permit : BlockIt,
            };
            Must(FwpmFilterAdd0(engine, ref filter, IntPtr.Zero, out _), $"add the rule \"{name}\"");
        }
        finally
        {
            Marshal.FreeHGlobal(owner);
            if (conditions != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(conditions);
            }
        }
    }

    // A step that must work, but for the answers given as fine (already there, or already gone).
    private static void Must(uint code, string what, params uint[] fine)
    {
        if (code != 0 && Array.IndexOf(fine, code) < 0)
        {
            throw new Win32Exception(unchecked((int) code), $"Windows would not {what} ({Said(code)}).");
        }
    }

    private static string Said(uint code) => code == 5 ? "access is denied" : new Win32Exception(unchecked((int) code)).Message.Trim().TrimEnd('.') is { Length: > 0 } text && !text.StartsWith("Unknown", StringComparison.Ordinal) ? text : $"error 0x{code:X8}";

    // --- What is written down, beside the uninstall lock's (Removal) ------------------------------------------------------

    private static string? Text(string name)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(Settings.InstalledKey);
            return key?.GetValue(name) as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return null;
        }
    }

    private static void Write(Action<RegistryKey> change)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        change(key);
    }

    // --- Windows' filtering platform (fwpuclnt.dll) ---------------------------------------------------------------------

    private const uint Winnt = 10; // RPC_C_AUTHN_WINNT
    private const uint Exists = 0x80320009, NoRule = 0x80320003, NoProvider = 0x80320005, NoLayer = 0x80320007, NotFound = 0x80320008;
    private const uint Equal = 0, AllSet = 6;
    private const uint Uint8 = 1, Uint16 = 2, Uint32 = 3, Blob = 12;
    private const uint BlockIt = 0x1001, Permit = 0x1002;

    private static readonly Guid ConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    private static readonly Guid ConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    private static readonly Guid AcceptV4 = new("e1cd9fe7-f4b5-4273-96c0-592e487b8650");
    private static readonly Guid AcceptV6 = new("a3b42c97-9f04-4672-b87e-cee9c483257f");
    private static readonly Guid AppId = new("d78e1e87-8644-4ea5-9437-d809ecefc971");
    private static readonly Guid Flags = new("632ce23b-5167-435c-86d7-e903684aa80c");
    private static readonly Guid IpProtocol = new("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
    private static readonly Guid RemotePort = new("c35a604d-d22b-4e1a-91b4-68f674ee674b");
    private static readonly Guid LocalPort = new("0c1ba1af-5765-453f-af22-a8f791ac775b");

    // The layouts are Windows' own (fwpmtypes.h). A value and a block of bytes are structs of their own there, lined up
    // on a pointer's size, so they are structs here too: side by side as plain fields they would sit four bytes early.
    [StructLayout(LayoutKind.Sequential)]
    private struct Value
    {
        public uint Kind;
        public IntPtr Is; // a small number itself, or where a bigger thing is

        public Value(uint kind, IntPtr value)
        {
            (Kind, Is) = (kind, value);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bytes
    {
        public uint Size;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Session
    {
        public Guid Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        public uint Flags;
        public uint WaitMs;
        public uint ProcessId;
        public IntPtr Sid;
        public IntPtr Username;
        public int KernelMode;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProviderData
    {
        public Guid Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        public uint Flags;
        public Bytes Data;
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
        public Bytes Data;
        public ushort Weight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Condition
    {
        public Guid Field;
        public uint Match;
        public Value Value;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Filter
    {
        public Guid Key;
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Description;
        public uint Flags;
        public IntPtr Provider;
        public Bytes Data;
        public Guid Layer;
        public Guid SubLayer;
        public Value Weight;
        public uint Conditions;
        public IntPtr Condition;
        public uint Action;
        public Guid ActionKey;
        public ulong Context; // a number or a key there: as long as the key, lined up as the number
        public ulong ContextRest;
        public IntPtr Reserved;
        public ulong Id;
        public Value Effective;
    }

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmEngineOpen0(string? server, uint authn, IntPtr identity, IntPtr session, out IntPtr engine);

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    private static extern uint FwpmEngineOpen0(string? server, uint authn, IntPtr identity, ref Session session, out IntPtr engine);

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
