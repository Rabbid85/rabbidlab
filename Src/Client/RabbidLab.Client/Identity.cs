using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace RabbidLab.Client;

/// <summary>the file is there but this account can't read it. Joining again would cut off the identity the service has</summary>
internal sealed class IdentityUnreadableException : Exception
{
    public IdentityUnreadableException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>who this computer is to its server, encrypted in a file only SYSTEM and administrators can open</summary>
internal sealed class Identity
{
    // older files don't start with this, those are encrypted for the service's own account
    private static readonly byte[] Mark = Encoding.ASCII.GetBytes("RLI2");

    public string Id { get; private set; } = "";
    public string Secret { get; private set; } = "";
    public string Server { get; private set; } = "";

    /// <summary>the Authorization header of every request</summary>
    public string Key => $"RabbidLab-Client {Id}:{Secret}";

    private static string FilePath => Folder.File("identity.dat");

    /// <summary>null when this computer has none</summary>
    public static Identity? Load()
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(FilePath);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            throw Unreadable(e);
        }

        var isMarked = file.Length > Mark.Length && file.Take(Mark.Length).SequenceEqual(Mark);
        var parts = Decrypt(file, isMarked).Split('\n');
        if (parts.Length != 3)
        {
            throw Unreadable(new InvalidDataException("The file is missing its ID, secret or server."));
        }

        if (!isMarked)
        {
            return Save(parts[0], parts[1], parts[2]);
        }

        return new Identity
        {
            Id = parts[0],
            Secret = parts[1],
            Server = parts[2],
        };
    }

    private static string Decrypt(byte[] file, bool isMarked)
    {
        try
        {
            var text = isMarked
                ? ProtectedData.Unprotect(file.Skip(Mark.Length).ToArray(), null, DataProtectionScope.LocalMachine)
                : ProtectedData.Unprotect(file, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(text);
        }
        catch (CryptographicException e)
        {
            throw Unreadable(e);
        }
    }

    public static Identity Save(string id, string secret, string server)
    {
        var text = Encoding.UTF8.GetBytes($"{id}\n{secret}\n{server}");
        var data = ProtectedData.Protect(text, null, DataProtectionScope.LocalMachine);
        var temp = FilePath + ".tmp";
        File.Delete(temp);
        using (var file = Create(temp))
        {
            file.Write(Mark, 0, Mark.Length);
            file.Write(data, 0, data.Length);

            // a power cut would leave it blank, and a blank one locks this computer out
            file.Flush(flushToDisk: true);
        }

        File.Delete(FilePath);
        File.Move(temp, FilePath);
        return new Identity
        {
            Id = id,
            Secret = secret,
            Server = server,
        };
    }

    // it's never there without its permissions, not even empty
    private static FileStream Create(string path)
    {
        if (Folder.TryingOut)
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }

        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            var sid = new SecurityIdentifier(who, null);
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        }

        return new FileStream(path, FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, security);
    }

    /// <summary>the next round joins again</summary>
    public static void Forget()
    {
        try
        {
            File.Delete(FilePath);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // tried again next round
        }
    }

    private static IdentityUnreadableException Unreadable(Exception e)
    {
        var message = $"Cannot read {FilePath} with this account ({Errors.MessageOf(e)}). "
            + "The Rabbid Lab Client service reads this file as SYSTEM. "
            + "To reconnect this computer, an administrator must delete the file.";
        return new IdentityUnreadableException(message, e);
    }
}
