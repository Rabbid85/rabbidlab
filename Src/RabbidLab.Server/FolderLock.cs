using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RabbidLab.Server;

/// <summary>Windows permissions that keep everybody out but administrators, SYSTEM and the account we run as</summary>
[SupportedOSPlatform("windows")]
internal static class FolderLock
{
    private const string ServiceAccounts = "S-1-5-80-";

    private static readonly WellKnownSidType[] TrustedKinds =
    [
        WellKnownSidType.BuiltinAdministratorsSid,
        WellKnownSidType.LocalSystemSid,
        WellKnownSidType.LocalServiceSid,
        WellKnownSidType.NetworkServiceSid,
    ];

    public static void Create(string path) => new DirectoryInfo(path).Create(OnlyUs());

    /// <summary>it inherits nothing, and only accounts we trust own it or get in</summary>
    public static bool IsLocked(string path)
    {
        var security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
        return security.AreAccessRulesProtected
            && IsTrusted(security.GetOwner(typeof(SecurityIdentifier)))
            && rules.All(r => r.AccessControlType == AccessControlType.Deny || IsTrusted(r.IdentityReference));
    }

    /// <summary>everything inside takes the folder's permissions, and an owner we trust</summary>
    public static void Lock(string path)
    {
        var folder = new DirectoryInfo(path);
        TakeOver(folder);
        folder.SetAccessControl(OnlyUs());

        // links are skipped, what they point at is somebody else's
        var everything = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        foreach (var inside in folder.EnumerateFileSystemInfos("*", everything))
        {
            if (inside is DirectoryInfo directory)
            {
                TakeOver(directory);
                directory.SetAccessControl(InheritOnly(new DirectorySecurity()));
            }
            else if (inside is FileInfo file)
            {
                TakeOver(file);
                file.SetAccessControl(InheritOnly(new FileSecurity()));
            }
        }
    }

    private static DirectorySecurity OnlyUs()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        SecurityIdentifier[] allowed =
        [
            new(WellKnownSidType.BuiltinAdministratorsSid, null),
            new(WellKnownSidType.LocalSystemSid, null),
            Us(),
        ];
        foreach (var account in allowed)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                account,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return security;
    }

    private static T InheritOnly<T>(T security) where T : FileSystemSecurity
    {
        security.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
        return security;
    }

    private static void TakeOver(DirectoryInfo directory)
    {
        if (!IsTrusted(directory.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))))
        {
            var security = new DirectorySecurity();
            security.SetOwner(Us());
            directory.SetAccessControl(security);
        }
    }

    private static void TakeOver(FileInfo file)
    {
        if (!IsTrusted(file.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))))
        {
            var security = new FileSecurity();
            security.SetOwner(Us());
            file.SetAccessControl(security);
        }
    }

    private static bool IsTrusted(IdentityReference? account) =>
        account is SecurityIdentifier sid
        && (Array.Exists(TrustedKinds, sid.IsWellKnown) || sid.Value.StartsWith(ServiceAccounts, StringComparison.Ordinal) || sid == Us());

    private static SecurityIdentifier Us()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!;
    }
}
