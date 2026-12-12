using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>A server lets its own client in without approval only when this proof is sent: a random value in a registry key only SYSTEM and administrators can open. A standard user on the server cannot write or read it, so they cannot join under the server's name.</summary>
internal static class JoinProof
{
    private const string Key = Settings.InstalledKey + @"\Join";
    private const string Value = "Proof";

    /// <summary>A new proof, kept where the server reads it; null when it cannot be kept (not the service).</summary>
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
            var locked = new RegistrySecurity();
            locked.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            {
                locked.AddAccessRule(new RegistryAccessRule(new SecurityIdentifier(sid, null), RegistryRights.FullControl, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
            }
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.CreateSubKey(Key, RegistryKeyPermissionCheck.ReadWriteSubTree, locked);
            key.SetAccessControl(locked); // made earlier, with other permissions
            key.SetValue(Value, proof);
            return proof;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }

    /// <summary>Gone once the join is answered: each proof is used once.</summary>
    public static void Forget()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            machine.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Not the service; the next join replaces it.
        }
    }
}
