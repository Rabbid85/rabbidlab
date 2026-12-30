using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RabbidLab.Client;

/// <summary>the network block itself, rules in Windows' own filtering engine. They stay over a restart</summary>
internal static partial class NetworkFilter
{
    // more than we have, so the rules of an older client go too
    private const int MostRules = 64;

    private const byte Tcp = 6;
    private const byte Udp = 17;
    private const byte IcmpV6 = 58;

    private static readonly Guid Owner = new("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e10");
    private static readonly Guid RulesLayer = new("b0b2a6f4-52c1-4d0e-9c7e-5a1f3c8d7e11");

    /// <summary>null when Windows won't say</summary>
    public static bool? IsOn()
    {
        if (FwpmEngineOpen0(null, WindowsSignIn, IntPtr.Zero, IntPtr.Zero, out var engine) != 0)
        {
            return null;
        }

        try
        {
            var key = RulesLayer;
            var code = FwpmSubLayerGetByKey0(engine, ref key, out var found);
            if (code == 0)
            {
                FwpmFreeMemory0(ref found);
                return true;
            }

            return code is NoLayer or NotFound ? false : null;
        }
        finally
        {
            FwpmEngineClose0(engine);
        }
    }

    /// <summary>null means it worked. Already on, the rules are made again</summary>
    public static string? TurnOn() => Change(engine =>
    {
        RemoveAll(engine);
        AddLayer(engine);
        AddRules(engine);
    });

    /// <summary>null means it worked</summary>
    public static string? TurnOff() => Change(RemoveAll);

    // all of it or nothing
    private static string? Change(Action<IntPtr> change)
    {
        var opened = FwpmEngineOpen0(null, WindowsSignIn, IntPtr.Zero, IntPtr.Zero, out var engine);
        if (opened != 0)
        {
            return $"Windows' filtering engine could not be opened ({Describe(opened)}).";
        }

        try
        {
            var begun = FwpmTransactionBegin0(engine, 0);
            if (begun != 0)
            {
                return $"Windows' filtering engine is busy ({Describe(begun)}).";
            }

            try
            {
                change(engine);
            }
            catch (Win32Exception e)
            {
                FwpmTransactionAbort0(engine);
                return e.Message;
            }

            var committed = FwpmTransactionCommit0(engine);
            return committed == 0 ? null : $"Windows did not keep the change ({Describe(committed)}).";
        }
        finally
        {
            FwpmEngineClose0(engine);
        }
    }

    private static void RemoveAll(IntPtr engine)
    {
        for (var number = 0; number < MostRules; number++)
        {
            var rule = RuleKey(number);
            Check(FwpmFilterDeleteByKey0(engine, ref rule), "remove a rule", NoRule, NotFound);
        }

        var layer = RulesLayer;
        var owner = Owner;
        Check(FwpmSubLayerDeleteByKey0(engine, ref layer), "remove the rules' layer", NoLayer, NotFound);
        Check(FwpmProviderDeleteByKey0(engine, ref owner), "remove the rules' owner", NoProvider, NotFound);
    }

    private static void AddLayer(IntPtr engine)
    {
        var provider = new ProviderData
        {
            Key = Owner,
            Name = "Rabbid Lab Client",
            Description = "Rules of the Rabbid Lab client.",
            Flags = Persistent,
        };
        Check(FwpmProviderAdd0(engine, ref provider, IntPtr.Zero), "add the rules' owner", Exists);

        using var owner = new NativeCopy<Guid>(Owner);
        var layer = new SubLayerData
        {
            Key = RulesLayer,
            Name = "Rabbid Lab Client network block",
            Description = "Blocks this computer's network while its IT team has blocked it.",
            Flags = Persistent,
            Provider = owner.Address,
            Weight = 0xFFFF,
        };
        Check(FwpmSubLayerAdd0(engine, ref layer, IntPtr.Zero), "add the rules' layer", Exists);
    }

    private static void AddRules(IntPtr engine)
    {
        using var self = Process.GetCurrentProcess();
        Check(FwpmGetAppIdFromFileName0(self.MainModule!.FileName, out var client), "name this client to Windows");
        try
        {
            var number = 0;
            foreach (var direction in Directions())
            {
                foreach (var rule in RulesFor(direction, client))
                {
                    AddRule(engine, number, direction, rule);
                    number++;
                }
            }
        }
        finally
        {
            FwpmFreeMemory0(ref client);
        }
    }

    private static Direction[] Directions() => new[]
    {
        new Direction("Out, IPv4", ConnectV4, isInward: false, isV6: false),
        new Direction("Out, IPv6", ConnectV6, isInward: false, isV6: true),
        new Direction("In, IPv4", AcceptV4, isInward: true, isV6: false),
        new Direction("In, IPv6", AcceptV6, isInward: true, isV6: true),
    };

    private static List<Rule> RulesFor(Direction direction, IntPtr client)
    {
        var rules = new List<Rule>
        {
            new("Block", isAllowed: false),
            new("This computer to itself", isAllowed: true, new Condition(Flags, AllSet, Number32, Loopback)),
            new("The Rabbid Lab client", isAllowed: true, new Condition(Program, Equal, Bytes, client)),
        };

        if (direction.IsInward)
        {
            rules.Add(new Rule("Getting an address", isAllowed: true, Protocol(Udp), Port(LocalPort, direction.IsV6 ? 546 : 68)));
        }
        else
        {
            rules.Add(new Rule("Name lookups", isAllowed: true, Protocol(Udp), Port(RemotePort, 53)));
            rules.Add(new Rule("Name lookups over TCP", isAllowed: true, Protocol(Tcp), Port(RemotePort, 53)));
            rules.Add(new Rule("Getting an address", isAllowed: true, Protocol(Udp), Port(RemotePort, direction.IsV6 ? 547 : 67)));
        }

        // without these IPv6 can't find its router, not even for our own connections
        if (direction.IsV6)
        {
            rules.Add(new Rule("IPv6's own messages", isAllowed: true, Protocol(IcmpV6)));
        }

        return rules;
    }

    private static Condition Protocol(byte protocol) => new(IpProtocol, Equal, Number8, (IntPtr) protocol);

    private static Condition Port(Guid side, int port) => new(side, Equal, Number16, (IntPtr) port);

    private static void AddRule(IntPtr engine, int number, Direction direction, Rule rule)
    {
        var name = $"{rule.Name} ({direction.Name})";
        using var owner = new NativeCopy<Guid>(Owner);
        using var conditions = new NativeCopy<Condition>(rule.Conditions);
        var filter = new Filter
        {
            Key = RuleKey(number),
            Name = "Rabbid Lab Client: " + name,
            Description = "",
            Flags = Persistent,
            Provider = owner.Address,
            Layer = direction.Layer,
            SubLayer = RulesLayer,
            Weight = new Value(Number8, (IntPtr) (rule.IsAllowed ? 10 : 1)),
            ConditionCount = (uint) rule.Conditions.Length,
            Conditions = conditions.Address,
            Action = rule.IsAllowed ? Permit : Block,
        };
        Check(FwpmFilterAdd0(engine, ref filter, IntPtr.Zero, out _), $"add the rule \"{name}\"");
    }

    private static Guid RuleKey(int number) => new(0xb0b2a6f4, 0x52c1, 0x4d0e, 0x9c, 0x7e, 0x5a, 0x1f, 0x3c, 0x8d, 0x7f, (byte) number);

    // fine is for things that are already there, or already gone
    private static void Check(uint code, string what, params uint[] fine)
    {
        if (code != 0 && Array.IndexOf(fine, code) < 0)
        {
            throw new Win32Exception(unchecked((int) code), $"Windows would not {what} ({Describe(code)}).");
        }
    }

    private static string Describe(uint code)
    {
        if (code == AccessDenied)
        {
            return "access is denied";
        }

        var text = new Win32Exception(unchecked((int) code)).Message.Trim().TrimEnd('.');
        var isUnknown = text.Length == 0 || text.StartsWith("Unknown", StringComparison.Ordinal);
        return isUnknown ? $"error 0x{code:X8}" : text;
    }

    private sealed class Direction
    {
        public Direction(string name, Guid layer, bool isInward, bool isV6)
        {
            Name = name;
            Layer = layer;
            IsInward = isInward;
            IsV6 = isV6;
        }

        public string Name { get; }
        public Guid Layer { get; }
        public bool IsInward { get; }
        public bool IsV6 { get; }
    }

    private sealed class Rule
    {
        public Rule(string name, bool isAllowed, params Condition[] conditions)
        {
            Name = name;
            IsAllowed = isAllowed;
            Conditions = conditions;
        }

        public string Name { get; }
        public bool IsAllowed { get; }
        public Condition[] Conditions { get; }
    }

    // the engine wants pointers to these
    private sealed class NativeCopy<T> : IDisposable where T : struct
    {
        public NativeCopy(params T[] items)
        {
            if (items.Length == 0)
            {
                return;
            }

            var size = Marshal.SizeOf<T>();
            Address = Marshal.AllocHGlobal(size * items.Length);
            for (var i = 0; i < items.Length; i++)
            {
                Marshal.StructureToPtr(items[i], Address + i * size, false);
            }
        }

        public IntPtr Address { get; }

        public void Dispose() => Marshal.FreeHGlobal(Address);
    }
}
