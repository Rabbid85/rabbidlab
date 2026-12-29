using System.Globalization;
using static RabbidLab.Server.AccountFlags;
using static RabbidLab.Server.DomainFilters;

namespace RabbidLab.Server;

/// <summary>accounts that are too weak, too powerful or just forgotten</summary>
internal static class DomainAccountChecks
{
    private const int BuiltInAdministrator = 500;
    private const int Guest = 501;
    private const int Krbtgt = 502;
    private const int DomainAdmins = 512;
    private const int SchemaAdmins = 518;
    private const int ProtectedUsers = 525;

    public static async Task Run(DomainReport report)
    {
        await CheckPasswords(report);
        await CheckAdmins(report);
        await CheckKerberos(report);
        await CheckStale(report);
        if (report.DomainSid is not null)
        {
            await report.Try("guest", "Guest account", () => CheckGuest(report));
            await report.Try("krbtgt", "krbtgt password last changed", () => CheckKrbtgt(report));
            await report.Try("admins", "Domain Admins members", () => CheckDomainAdmins(report));
            await report.Try("builtin", "Built-in Administrator used recently", () => CheckBuiltInAdministrator(report));
            await report.Try("protected", "Admins not in Protected Users", () => CheckProtectedUsers(report));
            await report.Try("schema", "Schema Admins has members", () => CheckSchemaAdmins(report));
        }

        await report.Try("operators", "Operator groups have members", () => CheckOperators(report));
        await report.Try("dnsadmins", "DnsAdmins has members", () => CheckDnsAdmins(report));
    }

    // most checks are just a filter, anything it finds is wrong
    private static Task Check(DomainReport report, string filter, DomainCheck check) =>
        report.Try(check.Key, check.Name, async () => report.AddFound(check, await report.Find(filter)));

    private static async Task CheckPasswords(DomainReport report)
    {
        await Check(report, $"(&{People}{Enabled}{HasFlag(PasswordNotRequired)})", new DomainCheck
        {
            Key = "notreq",
            Name = "Accounts that do not require a password",
            Recommended = "None",
            About = "PASSWD_NOTREQD allows an empty password regardless of the password policy.",
            Fix = "Clear \"Password not required\" on each account.",
            Act = "notreq-off",
        });
        await Check(report, $"(&{People}{Enabled}{HasFlag(DontExpire)})", new DomainCheck
        {
            Key = "neverexp",
            Name = "Passwords that never expire",
            Recommended = "Only service accounts with long random passwords",
            About = "A password that never changes stays valid for anyone who obtains it.",
            Fix = "Clear \"Password never expires\", or set a long random password.",
            Act = "noexpiry-off",
            Tone = "warn",
        });
        await Check(report, $"(&(objectClass=user){HasFlag(ReversiblePassword)})", new DomainCheck
        {
            Key = "revaccounts",
            Name = "Accounts with reversible password encryption",
            Recommended = "None",
            About = "Reversible encryption is equivalent to storing the password in plain text.",
            Fix = "Disable reversible encryption, then reset the password.",
            Act = "reversible-off",
        });
    }

    private static async Task CheckAdmins(DomainReport report)
    {
        await Check(report, $"(&{Admins}(servicePrincipalName=*))", new DomainCheck
        {
            Key = "kerbadmin",
            Name = "Admins with an SPN (Kerberoastable)",
            Recommended = "None",
            About = "Any signed-in user can request a service ticket for the account and crack its password offline.",
            Fix = "Remove the SPN, or run the service as a group Managed Service Account.",
        });
        await Check(report, $"(&{Admins}(!{HasFlag(NotDelegated)}))", new DomainCheck
        {
            Key = "sensitive",
            Name = "Admins that can be delegated",
            Recommended = "Sensitive and cannot be delegated",
            About = "A server trusted for delegation can impersonate them anywhere.",
            Fix = "Enable \"Account is sensitive and cannot be delegated\".",
            Act = "sensitive-on",
            Tone = "warn",
        });
        await Check(report, $"(&{Admins}(pwdLastSet<={DomainReport.ToFileTime(report.Now.AddYears(-3))}))", new DomainCheck
        {
            Key = "adminold",
            Name = "Admin passwords older than 3 years",
            Recommended = "Changed at least every 3 years",
            About = "An old admin password has had years to leak.",
            Fix = "Reset the password for each account.",
            Tone = "warn",
        });
        await Check(report, $"(&{Admins}(lastLogonTimestamp<={DomainReport.ToFileTime(report.Now.AddDays(-90))}))", new DomainCheck
        {
            Key = "admininactive",
            Name = "Admins not signed in for 90 days",
            Recommended = "Disabled",
            About = "Misuse of an unused admin account is unlikely to be noticed.",
            Fix = "Disable them.",
            Act = "disable",
            Tone = "warn",
        });
    }

    private static async Task CheckKerberos(DomainReport report)
    {
        await Check(report, $"(&(objectClass=user){HasFlag(TrustedForDelegation)}{NotController})", new DomainCheck
        {
            Key = "unconstrained",
            Name = "Unconstrained delegation",
            Recommended = "Only domain controllers",
            About = "Every user who signs in to it leaves a ticket that can be reused anywhere in the domain.",
            Fix = "Change it to constrained or resource-based delegation.",
        });
        await Check(report, $"(&{People}{HasFlag(NoPreauthNeeded)})", new DomainCheck
        {
            Key = "nopreauth",
            Name = "Accounts without Kerberos preauthentication",
            Recommended = "None",
            About = "Anyone can request a reply encrypted with the account's password and crack it offline (AS-REP roasting).",
            Fix = "Require Kerberos preauthentication.",
            Act = "preauth-on",
        });
        await Check(report, $"(&{People}{Enabled}(servicePrincipalName=*)(!(adminCount=1))(!(sAMAccountName=krbtgt)))", new DomainCheck
        {
            Key = "spnusers",
            Name = "User accounts with an SPN",
            Recommended = "Group Managed Service Accounts",
            About = "Their tickets can be cracked offline (Kerberoasting), so the password must be long.",
            Fix = "Move the service to a group Managed Service Account, or set a password of 25 or more characters.",
            Tone = "warn",
        });
        await Check(report, $"(&(objectClass=user){HasFlag(DesKeysOnly)})", new DomainCheck
        {
            Key = "des",
            Name = "Accounts using DES",
            Recommended = "None",
            About = "DES encryption is obsolete and easily broken.",
            Fix = "Clear \"Use only Kerberos DES encryption types\".",
            Act = "des-off",
        });
    }

    private static async Task CheckStale(DomainReport report)
    {
        await Check(report, $"(&{People}{Enabled}{UnusedSince(report.Now.AddDays(-180))})", new DomainCheck
        {
            Key = "inactiveusers",
            Name = "Users not signed in for 180 days",
            Recommended = "Disabled, then deleted",
            About = "Unused accounts are an unmonitored way in.",
            Fix = "Disable them, then delete them after a waiting period.",
            Act = "disable",
            Tone = "warn",
        });
        await Check(report, $"(&{Computers}{Enabled}{NotController}{UnusedSince(report.Now.AddDays(-90))})", new DomainCheck
        {
            Key = "inactivepcs",
            Name = "Computers inactive for 90 days",
            One = "computer",
            Many = "computers",
            Recommended = "Disabled, then deleted",
            About = "Each computer account has a password that can be misused.",
            Fix = "Disable them, then delete them after a waiting period.",
            Act = "disable",
            Tone = "warn",
        });
        await Check(report, $"(&{Computers}{Enabled}{UnsupportedWindows()})", new DomainCheck
        {
            Key = "oldos",
            Name = "Computers running unsupported Windows",
            One = "computer",
            Many = "computers",
            Recommended = "None",
            About = "These versions no longer receive security updates.",
            Fix = "Upgrade or retire them.",
        });
        await Check(report, "(sIDHistory=*)", new DomainCheck
        {
            Key = "sidhistory",
            Name = "Accounts with SID history",
            Recommended = "None",
            About = "An old SID can carry permissions from a former domain and can hide admin rights.",
            Fix = "Clear SID history after the migration is complete.",
            Tone = "warn",
        });
    }

    // something made last week that never signed in isn't stale
    private static string UnusedSince(DateTime time) =>
        $"(|(lastLogonTimestamp<={DomainReport.ToFileTime(time)})(&(!(lastLogonTimestamp=*))(whenCreated<={DirectoryTools.ToStamp(time)})))";

    private static string UnsupportedWindows()
    {
        string[] systems =
        [
            "*XP*",
            "*Vista*",
            "*Windows 7*",
            "*Windows 8*",
            "Windows 10*",
            "*2000*",
            "*2003*",
            "*2008*",
            "*2012*",
        ];
        return $"(|{string.Concat(systems.Select(system => $"(operatingSystem={system})"))})";
    }

    private static async Task CheckGuest(DomainReport report)
    {
        var guest = await report.FindWellKnown(Guest, "userAccountControl");
        var isOn = guest is not null && ((guest.Number("userAccountControl") ?? Disabled) & Disabled) == 0;
        report.Add(new AdSetting
        {
            Key = "guest",
            Name = "Guest account",
            Now = guest is null ? "Not found" : DescribeGuest(isOn),
            Recommended = "Disabled",
            Tone = isOn ? "bad" : "good",
            About = "The Guest account allows sign-in without a password.",
            Value = isOn ? 1 : 0,
        });
    }

    private static string DescribeGuest(bool isOn) => isOn ? "Enabled" : "Disabled";

    private static async Task CheckKrbtgt(DomainReport report)
    {
        var krbtgt = await report.FindWellKnown(Krbtgt, "pwdLastSet");
        var changed = DirectoryTools.ReadFileTime(krbtgt?.Number("pwdLastSet"));
        var days = DaysSince(report, changed);
        report.Add(new AdSetting
        {
            Key = "krbtgt",
            Name = "krbtgt password last changed",
            Now = changed is null ? "Could not be read" : $"{DomainReport.DescribeDays(days)} ({changed:yyyy-MM-dd})",
            Recommended = "Within 180 days",
            Tone = days switch
            {
                null => "unknown",
                <= 180 => "good",
                _ => "warn",
            },
            About = "The krbtgt account signs every Kerberos ticket. Reset its password twice, a day apart, to invalidate old tickets.",
        });
    }

    private static int? DaysSince(DomainReport report, DateTime? time) =>
        time is null ? null : (int) (report.Now - time.Value).TotalDays;

    private static async Task CheckDomainAdmins(DomainReport report)
    {
        var group = await report.FindWellKnown(DomainAdmins, "member");
        var count = group?.Many("member").Count;
        if (count is not null)
        {
            // having it as the primary group counts too, AD just doesn't list those as members
            count += (await report.Ad.FindAll($"(primaryGroupID={DomainAdmins})", "cn")).Count;
        }

        report.Add(new AdSetting
        {
            Key = "admins",
            Name = "Domain Admins members",
            Now = count?.ToString(CultureInfo.InvariantCulture) ?? "Could not be read",
            Recommended = "5 or fewer",
            Tone = count switch
            {
                null => "unknown",
                <= 5 => "good",
                _ => "warn",
            },
            About = "Domain Admins have full control of the domain. Keep the membership small.",
        });
    }

    private static async Task CheckBuiltInAdministrator(DomainReport report)
    {
        var admin = await report.FindWellKnown(BuiltInAdministrator, "lastLogonTimestamp");
        var days = DaysSince(report, DirectoryTools.ReadFileTime(admin?.Number("lastLogonTimestamp")));
        var isRecent = days <= 30;
        report.Add(new AdSetting
        {
            Key = "builtin",
            Name = "Built-in Administrator used recently",
            Now = DomainReport.DescribeDays(days),
            Recommended = "Not used. Each admin has a personal account",
            Tone = isRecent ? "warn" : "good",
            About = "Its name and SID are well known, so it is the first account attackers try.",
            Fix = isRecent ? "Give each admin a personal account and stop using the built-in Administrator." : null,
        });
    }

    private static async Task CheckProtectedUsers(DomainReport report)
    {
        const string Name = "Admins not in Protected Users";
        const string Recommended = "All admins in Protected Users";
        var group = await report.FindWellKnown(ProtectedUsers, "cn");
        if (group is null)
        {
            report.Add(new AdSetting
            {
                Key = "protected",
                Name = Name,
                Now = "Protected Users group not found",
                Recommended = Recommended,
                Tone = "warn",
                About = "Protected Users requires the Windows Server 2012 R2 domain functional level.",
                Fix = "Raise the domain functional level.",
            });
            return;
        }

        var outside = await report.Find($"(&{Admins}(!(memberOf={ActiveDirectory.Escape(group.Dn)})))");
        report.AddFound(
            new DomainCheck
            {
                Key = "protected",
                Name = Name,
                Recommended = Recommended,
                About = "Protected Users blocks NTLM, DES, RC4 and delegation for its members.",
                Fix = "Add the admins to Protected Users. Test with one account first, because members cannot use NTLM.",
                Tone = "warn",
            },
            outside);
    }

    private static async Task CheckSchemaAdmins(DomainReport report)
    {
        var group = await report.FindWellKnown(SchemaAdmins, "cn");
        report.AddFound(
            new DomainCheck
            {
                Key = "schema",
                Name = "Schema Admins has members",
                One = "member",
                Many = "members",
                Recommended = "Empty until needed",
                About = "Schema changes cannot be undone. Add a member only for the change, then remove them.",
                Fix = "Remove all members from Schema Admins.",
                Tone = "warn",
            },
            await report.FindMembersOf(group));
    }

    private static async Task CheckOperators(DomainReport report)
    {
        // Account, Server, Print and Backup Operators
        const string Operators = "(|(objectSid=S-1-5-32-548)(objectSid=S-1-5-32-549)(objectSid=S-1-5-32-550)(objectSid=S-1-5-32-551))";
        var groups = await report.Ad.FindAll($"(&(objectClass=group){Operators})", "cn");
        var inAny = string.Concat(groups.Select(group => $"(memberOf={ActiveDirectory.Escape(group.Dn)})"));
        report.AddFound(
            new DomainCheck
            {
                Key = "operators",
                Name = "Operator groups have members",
                One = "member",
                Many = "members",
                Recommended = "Empty",
                About = "Account, Server, Print and Backup Operators can sign in to domain controllers, and Backup Operators can copy the AD database.",
                Fix = "Delegate only the permissions needed instead.",
                Tone = "warn",
            },
            groups.Count == 0 ? [] : await report.Find($"(|{inAny})"));
    }

    private static async Task CheckDnsAdmins(DomainReport report)
    {
        var group = await report.Ad.FindFirst("(&(objectClass=group)(sAMAccountName=DnsAdmins))", "cn");
        report.AddFound(
            new DomainCheck
            {
                Key = "dnsadmins",
                Name = "DnsAdmins has members",
                One = "member",
                Many = "members",
                Recommended = "Empty",
                About = "Members of DnsAdmins can make the DNS service on domain controllers load any DLL, which runs as SYSTEM.",
                Fix = "Remove the members and manage DNS as a Domain Admin instead.",
                Tone = "info",
            },
            await report.FindMembersOf(group));
    }
}
