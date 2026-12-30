using System;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>
/// lets the client on the server itself in without approval: a random value in a key only administrators can open.
/// Without it a standard user on the server could join under the server's name
/// </summary>
internal static class JoinProof
{
    private const string Key = Settings.InstalledKey + @"\Join";
    private const string Value = "Proof";

    /// <summary>a new one, put where the server reads it. Null when we're not the service</summary>
    public static string? Make()
    {
        var bytes = new byte[32];
        using (var random = RandomNumberGenerator.Create())
        {
            random.GetBytes(bytes);
        }

        var proof = BitConverter.ToString(bytes).Replace("-", "");
        try
        {
            var permissions = OnlyAdministrators();
            using var machine = MachineKey.Root();
            using var key = machine.CreateSubKey(Key, RegistryKeyPermissionCheck.ReadWriteSubTree, permissions);

            // it could be there already with other permissions
            key.SetAccessControl(permissions);
            key.SetValue(Value, proof);
            return proof;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            return null;
        }
    }

    private static RegistrySecurity OnlyAdministrators()
    {
        var permissions = new RegistrySecurity();
        permissions.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            permissions.AddAccessRule(new RegistryAccessRule(
                new SecurityIdentifier(who, null),
                RegistryRights.FullControl,
                InheritanceFlags.ContainerInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return permissions;
    }

    /// <summary>each one is good for one join</summary>
    public static void Forget()
    {
        try
        {
            MachineKey.Delete(Key);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // not the service, the next join replaces it
        }
    }
}
