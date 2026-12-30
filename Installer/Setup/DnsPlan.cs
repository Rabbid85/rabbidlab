#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace RabbidLab.Setup;

public sealed class DnsZoneInfo
{
    public string Name = "";

    /// <summary>the server can write to its copy, always so for a zone kept in Active Directory</summary>
    public bool Primary;
    public bool Reverse;
}

public sealed class DnsRecordInfo
{
    /// <summary>A, AAAA, CNAME, TXT and so on</summary>
    public string Type = "";
    public string Data = "";
}

/// <summary>everything known about a name before it's added</summary>
public sealed class DnsFacts
{
    /// <summary>in full, like rabbidlab.contoso.local</summary>
    public string Name = "";

    /// <summary>the domain controller it was all read from, and where the name would be added</summary>
    public string Server = "";
    public List<DnsZoneInfo> Zones = new List<DnsZoneInfo>();

    /// <summary>what's at the name now</summary>
    public List<DnsRecordInfo> Records = new List<DnsRecordInfo>();

    /// <summary>this computer's full name, the alias points at it</summary>
    public string Target = "";

    /// <summary>what DNS says this computer's addresses are</summary>
    public List<string> TargetAddresses = new List<string>();

    /// <summary>what they really are</summary>
    public List<string> MyAddresses = new List<string>();

    /// <summary>another computer in Active Directory with this name, or null</summary>
    public string ClashingComputer;
}

public enum DnsVerdict
{
    CanAdd,

    /// <summary>the name already leads to this computer</summary>
    AlreadyHere,

    /// <summary>in use for something else</summary>
    Taken,

    /// <summary>no zone for it, a read-only one, or a name that belongs to something else</summary>
    CantAdd,

    /// <summary>this computer's own name isn't right in DNS, so an alias of it leads nowhere</summary>
    NoTarget,

    /// <summary>whoever is asking can't change DNS</summary>
    NoRights,

    /// <summary>no DNS server answered</summary>
    Unreachable,
}

/// <summary>decides if an alias (CNAME) can be added; a record that's already there is never changed</summary>
public static class DnsPlan
{
    public static string Clean(string name) => (name ?? "").Trim().TrimEnd('.').ToLowerInvariant();

    /// <summary>the longest forward zone the name is in, or null</summary>
    public static DnsZoneInfo ZoneFor(string name, IEnumerable<DnsZoneInfo> zones)
    {
        name = Clean(name);
        return zones
            .Where(zone => !zone.Reverse && zone.Name.Length > 0)
            .Where(zone => name == Clean(zone.Name) || name.EndsWith("." + Clean(zone.Name), StringComparison.Ordinal))
            .OrderByDescending(zone => zone.Name.Length)
            .FirstOrDefault();
    }

    public static DnsVerdict Decide(DnsFacts facts, out string zone, out string message)
    {
        var name = Clean(facts.Name);
        var target = Clean(facts.Target);
        var found = ZoneFor(name, facts.Zones);
        zone = found == null ? null : Clean(found.Name);

        if (name == target)
        {
            message = $"{name} is the name of this computer. No alias record is required.";
            return DnsVerdict.AlreadyHere;
        }

        if (facts.Records != null && facts.Records.Count > 0)
        {
            return DecideExisting(facts, name, target, out message);
        }

        if (facts.ClashingComputer != null)
        {
            message = $"The computer account {facts.ClashingComputer} in Active Directory uses this name, and an alias record would conflict with its host (A) record. Choose a different name.";
            return DnsVerdict.CantAdd;
        }

        if (found == null)
        {
            message = $"{facts.Server} has no DNS zone that contains {name}. Create an alias (CNAME) record that points to {target} on the DNS server that hosts the zone for this name.";
            return DnsVerdict.CantAdd;
        }

        if (name == zone)
        {
            message = $"{name} is the name of a DNS zone and cannot be used as an alias. Choose a name within the zone, such as rabbidlab.{name}.";
            return DnsVerdict.CantAdd;
        }

        if (!found.Primary)
        {
            message = $"{facts.Server} holds a read-only copy of the {zone} zone, so Setup cannot create records in it. Create the alias (CNAME) record for {name} on the DNS server that hosts the primary zone.";
            return DnsVerdict.CantAdd;
        }

        var problem = TargetProblem(facts, target);
        if (problem != null)
        {
            message = problem;
            return DnsVerdict.NoTarget;
        }

        message = $"Setup can create an alias (CNAME) record for this name in the {zone} zone on {facts.Server}.";
        return DnsVerdict.CanAdd;
    }

    private static DnsVerdict DecideExisting(DnsFacts facts, string name, string target, out string message)
    {
        var records = facts.Records;
        var aliases = records.Where(record => record.Type == "CNAME").ToList();
        if (aliases.Count > 0)
        {
            var hasOnlyAliases = records.Count == aliases.Count;
            var elsewhere = aliases.Select(record => Clean(record.Data)).FirstOrDefault(data => data != target || !hasOnlyAliases);
            if (elsewhere == null)
            {
                message = $"An alias (CNAME) record for {name} that points to this computer already exists.";
                return DnsVerdict.AlreadyHere;
            }

            message = $"{name} already exists in DNS as an alias (CNAME) of {elsewhere}. Setup does not modify existing records. Choose a different name, or update the record on the DNS server.";
            return DnsVerdict.Taken;
        }

        var addresses = records.Where(record => record.Type == "A" || record.Type == "AAAA").ToList();
        if (addresses.Count > 0)
        {
            var elsewhere = addresses.Select(record => record.Data.Trim()).FirstOrDefault(address => !facts.MyAddresses.Contains(address));
            if (elsewhere != null)
            {
                message = $"{name} already exists in DNS and resolves to {elsewhere}. Setup does not modify existing records. Choose a different name, or update the record on the DNS server.";
                return DnsVerdict.Taken;
            }

            if (records.Count > addresses.Count)
            {
                message = $"{name} already has other records in DNS. Setup does not modify existing records. Choose a different name.";
                return DnsVerdict.Taken;
            }

            message = $"A host (A or AAAA) record for {name} that points to this computer already exists.";
            return DnsVerdict.AlreadyHere;
        }

        message = $"{name} already has a record of type {records[0].Type} in DNS. An alias (CNAME) record cannot share its name with other records. Choose a different name.";
        return DnsVerdict.Taken;
    }

    // the alias leads to this computer's own name, so that one has to be right first
    private static string TargetProblem(DnsFacts facts, string target)
    {
        if (facts.TargetAddresses == null || facts.TargetAddresses.Count == 0)
        {
            return $"This computer's host (A) record, {target}, is not registered in DNS, so an alias that points to it would not resolve. Run ipconfig /registerdns on this computer, wait one minute, and then try again.";
        }

        if (!facts.TargetAddresses.Any(address => facts.MyAddresses.Contains(address.Trim())))
        {
            return $"This computer's host (A) record, {target}, resolves to {facts.TargetAddresses[0]}, which is not an address of this computer. Correct the record (for example, by running ipconfig /registerdns), and then try again.";
        }

        return null;
    }
}
