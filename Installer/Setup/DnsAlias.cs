using System;
using System.Collections.Generic;
using System.DirectoryServices.ActiveDirectory;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace RabbidLab.Setup;

/// <summary>a reason in plain words why the alias can't be added or removed</summary>
public sealed class DnsProblem(string message) : Exception(message);

public sealed class DnsAdded
{
    public string Server;
    public string Zone;

    /// <summary>false when the name already led to this computer</summary>
    public bool IsNew;

    /// <summary>how it went, for the last page</summary>
    public string Message;
}

/// <summary>a second name for this computer in the domain's DNS, as whoever runs Setup; takes DNS admin rights</summary>
public static class DnsAlias
{
    public enum Found { Nothing, ThisServer, Elsewhere }

    /// <summary>where the name leads now, and the address or name it leads to</summary>
    public static (Found Found, string Where) Lookup(string name)
    {
        try
        {
            var entry = Dns.GetHostEntry(name);
            var own = new HashSet<string>(ThisComputer.Addresses()) { "127.0.0.1", "::1" };
            var isThisServer = string.Equals(entry.HostName, ThisComputer.FullName, StringComparison.OrdinalIgnoreCase)
                || entry.AddressList.Any(address => own.Contains(address.ToString()));
            if (isThisServer)
            {
                return (Found.ThisServer, entry.HostName);
            }

            var first = entry.AddressList.FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork);
            return (Found.Elsewhere, first?.ToString() ?? entry.HostName);
        }
        catch (Exception e) when (e is SocketException || e is ArgumentException)
        {
            return (Found.Nothing, "");
        }
    }

    /// <summary>whether Setup could add the name; changes nothing</summary>
    public static (DnsVerdict Verdict, string Message) Check(string name)
    {
        try
        {
            var verdict = DnsPlan.Decide(DnsServer.ReadFacts(name), out _, out var message);
            return (verdict, message);
        }
        catch (Exception e) when (DnsServer.IsNoRights(e))
        {
            return (DnsVerdict.NoRights, "Your account does not have permission to create DNS records. This requires DNS administrator permissions, such as membership in Domain Admins. Create the record on the DNS server manually, or run Setup as a domain administrator.");
        }
        catch (Exception e) when (e is DnsProblem || e is ManagementException || e is COMException || e is ActiveDirectoryObjectNotFoundException
            || e is ActiveDirectoryOperationException)
        {
            return (DnsVerdict.Unreachable, $"Setup could not query DNS: {Explain(e)}. To use this name, create an alias (CNAME) record for it on the DNS server.");
        }
    }

    /// <summary>throws with the reason when the name can't be added</summary>
    public static DnsAdded Add(string name)
    {
        var facts = DnsServer.ReadFacts(name);
        var verdict = DnsPlan.Decide(facts, out var zone, out var message);
        if (verdict == DnsVerdict.AlreadyHere)
        {
            return new DnsAdded { Server = facts.Server, Zone = zone, Message = message };
        }

        if (verdict != DnsVerdict.CanAdd)
        {
            throw new DnsProblem(message);
        }

        var server = new DnsServer(facts.Server);
        server.CreateAlias(zone, facts.Name, facts.Target);
        if (!server.HasAlias(zone, facts.Name, facts.Target))
        {
            throw new DnsProblem($"{facts.Server} accepted the record for {facts.Name}, but the record does not appear in the {zone} zone. Verify the zone on {facts.Server}");
        }

        var added = $"Created the alias (CNAME) record {facts.Name}, which points to {facts.Target}, on {facts.Server}.";
        return new DnsAdded
        {
            Server = facts.Server,
            Zone = zone,
            IsNew = true,
            Message = ResolvesSoon(facts.Name)
                ? added + " The name resolves from this computer."
                : added + " The name does not resolve from this computer yet. The record reaches the other domain controllers through Active Directory replication, typically within a few minutes.",
        };
    }

    /// <summary>only when it still points here; says how it went</summary>
    public static string Remove(string name, string zone, string server, string target)
    {
        name = DnsPlan.Clean(name);
        target = DnsPlan.Clean(target);
        Exception last = null;
        foreach (var address in new[] { server }.Concat(DnsServer.Nearest()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dns = DnsServer.TryConnect(address, out var problem);
            if (dns != null)
            {
                return RemoveFrom(dns, zone, name, target);
            }

            last = problem;
        }

        throw last ?? new DnsProblem("no DNS server on a domain controller could be reached");
    }

    /// <summary>why it failed, as part of a sentence</summary>
    public static string Explain(Exception e)
    {
        var message = e.Message.Trim().TrimEnd('.');
        if (e is DnsProblem)
        {
            return message;
        }

        if (DnsServer.IsNoRights(e))
        {
            return "the account running Setup does not have DNS administrator permissions, such as membership in Domain Admins";
        }

        if (e is ActiveDirectoryObjectNotFoundException)
        {
            return "no domain controller responded";
        }

        return e is COMException ? $"the DNS server on the domain controller could not be reached ({message})" : message;
    }

    private static string RemoveFrom(DnsServer server, string zone, string name, string target)
    {
        if (!server.DeleteAlias(zone, name, target))
        {
            return server.Records(zone, name).Count == 0
                ? $"The DNS record for {name} no longer exists."
                : $"The DNS record for {name} no longer points to this computer. Setup did not modify it.";
        }

        if (server.HasAlias(zone, name, target))
        {
            throw new DnsProblem($"the alias (CNAME) record for {name} is still present on {server.Address} after deletion");
        }

        ForgetLookup(name);
        return $"Removed the alias (CNAME) record {name} from {server.Address}.";
    }

    // the record can still be on its way to the DNS server this computer asks
    private static bool ResolvesSoon(string name)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            ForgetLookup(name);
            if (Lookup(name).Found == Found.ThisServer)
            {
                return true;
            }

            Thread.Sleep(2000);
        }

        return false;
    }

    // windows remembers that a name didn't exist
    private static void ForgetLookup(string name)
    {
        try
        {
            DnsFlushResolverCacheEntry(name);
        }
        catch (EntryPointNotFoundException)
        {
            // older Windows, it forgets by itself in a few minutes
        }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCacheEntry_W", CharSet = CharSet.Unicode)]
    private static extern bool DnsFlushResolverCacheEntry(string name);
}
