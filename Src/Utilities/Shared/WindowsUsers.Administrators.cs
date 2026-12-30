using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace RabbidLab.Shared;

// who's in Administrators, domain accounts too. An account that was deleted shows as its SID here, the .NET classes fail on it
public static partial class WindowsUsers
{
    private const string AdministratorsSid = "S-1-5-32-544";
    private const int NotAMember = 1377;
    private const int AlreadyAMember = 1378;

    /// <summary>everybody in this computer's Administrators group</summary>
    public static List<WindowsMember> Admins()
    {
        const int moreData = 234;
        const int anyLength = -1;
        var group = AdministratorsName();
        var found = new List<WindowsMember>();
        var resume = IntPtr.Zero;
        int status;
        do
        {
            status = NetLocalGroupGetMembers(null, group, 2, out var buffer, anyLength, out var count, out _, ref resume);
            if (status is not (0 or moreData))
            {
                throw new Win32Exception(status);
            }

            try
            {
                var size = Marshal.SizeOf(typeof(MemberDetails));
                for (var i = 0; i < count && found.Count < WindowsMember.Max; i++)
                {
                    var member = (MemberDetails) Marshal.PtrToStructure(IntPtr.Add(buffer, i * size), typeof(MemberDetails))!;
                    found.Add(MemberOf(member));
                }
            }
            finally
            {
                NetApiBufferFree(buffer);
            }
        }
        while (status == moreData && found.Count < WindowsMember.Max);

        return found;
    }

    // the accounts are still worth sending without it
    private static List<WindowsMember>? AdminsOrNone()
    {
        try
        {
            return Admins();
        }
        catch (SystemException)
        {
            return null;
        }
    }

    private static WindowsMember MemberOf(MemberDetails member)
    {
        var sid = member.Sid == IntPtr.Zero ? null : new SecurityIdentifier(member.Sid).Value;
        var name = string.IsNullOrEmpty(member.DomainAndName) ? sid ?? "" : member.DomainAndName!;
        return new WindowsMember
        {
            Name = name,
            Sid = sid,
            Kind = KindOf(member.Type, name, sid),
        };
    }

    private static string KindOf(int type, string name, string? sid)
    {
        const int user = 1;
        const int group = 2;
        const int alias = 4;
        const int wellKnown = 5;
        const int computer = 9;

        var isLocal = name.StartsWith(Environment.MachineName + "\\", StringComparison.OrdinalIgnoreCase);
        switch (type)
        {
            case user:
                return isLocal ? "local" : "user";
            case group:
            case alias:
                // a domain has aliases of its own, only this computer's and BUILTIN's are local groups
                var isBuiltIn = sid is not null && sid.StartsWith("S-1-5-32-", StringComparison.Ordinal);
                return isLocal || isBuiltIn ? "localgroup" : "group";
            case wellKnown:
                return "wellknown";
            case computer:
                return "computer";
            default:
                return "unknown";
        }
    }

    // it has another name in every language
    private static string AdministratorsName()
    {
        var name = new SecurityIdentifier(AdministratorsSid).Translate(typeof(NTAccount)).Value;
        return name.Substring(name.IndexOf('\\') + 1);
    }

    private static AccountAnswer ChangeAdmins(AccountOrder order)
    {
        var group = AdministratorsName();
        var problems = new List<string>();
        var changed = 0;
        foreach (var name in Names(order.Add))
        {
            var member = new MemberName { DomainAndName = name };
            var status = NetLocalGroupAddMembers(null, group, 3, ref member, 1);
            if (status is 0 or AlreadyAMember)
            {
                changed++;
            }
            else
            {
                problems.Add($"{name}: {Explain(status)}");
            }
        }

        foreach (var text in Names(order.Remove))
        {
            if (SidOf(text) is not { } sid)
            {
                problems.Add($"{text}: not a valid SID");
                continue;
            }

            var status = RemoveMember(group, sid);
            if (status is 0 or NotAMember)
            {
                changed++;
            }
            else
            {
                problems.Add($"{NameOf(sid)}: {Explain(status)}");
            }
        }

        var warning = problems.Count == 0 ? null : string.Join("; ", problems) + ".";
        if (changed == 0 && warning is not null)
        {
            return AccountAnswer.Failed(null, $"Could not change the Administrators group on {Environment.MachineName}. {warning}");
        }

        return new AccountAnswer
        {
            Ok = true,
            Warning = warning,
            Admins = AdminsOrNone(),
        };
    }

    private static int RemoveMember(string group, SecurityIdentifier sid)
    {
        var bytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(bytes, 0);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var member = new MemberSid { Sid = pinned.AddrOfPinnedObject() };
            return NetLocalGroupDelMembers(null, group, 0, ref member, 1);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static SecurityIdentifier? SidOf(string text)
    {
        try
        {
            return new SecurityIdentifier(text);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string NameOf(SecurityIdentifier sid)
    {
        try
        {
            return sid.Translate(typeof(NTAccount)).Value;
        }
        catch (IdentityNotMappedException)
        {
            return sid.Value;
        }
    }

    private static string Explain(int status) => status switch
    {
        5 => "access denied",
        1371 => "Windows does not allow changes to this special account or group",
        1387 => "no account with that name exists",
        1388 => "that type of account cannot be added to a local group",
        _ => MessageOf(new Win32Exception(status)),
    };

    // LOCALGROUP_MEMBERS_INFO_2, 3 and 0
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MemberDetails
    {
        public IntPtr Sid;
        public int Type;
        public string? DomainAndName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MemberName
    {
        public string DomainAndName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemberSid
    {
        public IntPtr Sid;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetLocalGroupGetMembers(
        string? server,
        string group,
        int level,
        out IntPtr buffer,
        int longest,
        out int count,
        out int total,
        ref IntPtr resume);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetLocalGroupAddMembers(string? server, string group, int level, ref MemberName member, int count);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetLocalGroupDelMembers(string? server, string group, int level, ref MemberSid member, int count);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);
}
