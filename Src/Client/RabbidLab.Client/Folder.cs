using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>somebody else's file or folder sits where one of ours goes, and won't move</summary>
internal sealed class NotOursException : IOException
{
    public NotOursException(string path, Exception? inner)
        : base($"{path} was made by another account and can't be moved aside.", inner)
    {
    }
}

/// <summary>%ProgramData%\Rabbid Lab Client. Everyone reads it, only SYSTEM and administrators write in it</summary>
internal static class Folder
{
    private const int FileNotFound = 2;
    private const int PathNotFound = 3;

#if DEBUG
    private static readonly string? Override = Environment.GetEnvironmentVariable("RABBIDLAB_CLIENT_DATA");
#else
    // the client that ships never takes its folder from the environment
    private static readonly string? Override = null;
#endif

    /// <summary>a debug build with a folder of its own, its permissions are left alone</summary>
    public static bool TryingOut => Override is not null;

    public static string Data { get; } = Override
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Rabbid Lab Client");

    /// <summary>downloaded updates, closed to users</summary>
    public static string Updates => Path.Combine(Data, "Updates");

    /// <summary>scripts while they run, closed to users</summary>
    public static string Jobs => Path.Combine(Data, "Jobs");

    /// <summary>what only the service reads, closed to users</summary>
    public static string Service => Path.Combine(Data, "Service");

    public static string File(string name) => Path.Combine(Data, name);

    /// <summary>a file in the service's own folder</summary>
    public static string Kept(string name) => Path.Combine(Service, name);

    /// <summary>
    /// makes the folders and sets who may open them, never from the tray.
    /// False when something planted there won't move, then nothing in it is read or written
    /// </summary>
    public static bool Secure()
    {
        try
        {
            if (TryingOut)
            {
                Directory.CreateDirectory(Updates);
                Directory.CreateDirectory(Jobs);
                Directory.CreateDirectory(Service);
                return true;
            }

            var wasLocked = Lock(Data, canUsersRead: true);
            if (!wasLocked)
            {
                DeletePlanted();
            }

            Lock(Updates, canUsersRead: false);
            Lock(Jobs, canUsersRead: false);
            Lock(Service, canUsersRead: false);

            DeleteOldScripts();
            MoveOldFiles();
            return true;
        }
        catch (NotOursException)
        {
            return false;
        }
        catch (Exception)
        {
            // not an administrator, or Windows refused. The service starts anyway and needs the folder
            CreateData();
            return true;
        }
    }

    // the folder was open until now, so a user could have put files and links in it
    private static void DeletePlanted()
    {
        foreach (var file in Directory.GetFiles(Data))
        {
            var isLink = IsLink(System.IO.File.GetAttributes(file));
            if (isLink || !IsOurs(System.IO.File.GetAccessControl(file, AccessControlSections.Owner)))
            {
                System.IO.File.Delete(file);
            }
        }
    }

    // the computer restarted in the middle of a job
    private static void DeleteOldScripts()
    {
        foreach (var file in Directory.GetFiles(Jobs))
        {
            System.IO.File.Delete(file);
        }
    }

    private static void CreateData()
    {
        try
        {
            Directory.CreateDirectory(Updates);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // whatever writes there next says why it can't
        }
    }

    // true when it was right already. Anything that isn't a folder of ours is renamed, never followed
    private static bool Lock(string path, bool canUsersRead)
    {
        var security = PermissionsFor(canUsersRead);
        var isNew = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using (var held = Hold(path, out var attributes, out var exists))
            {
                if (!exists)
                {
                    // checked again next time around, something could have got there first
                    Directory.CreateDirectory(path, security);
                    isNew = true;
                    continue;
                }

                if (held is not null && !IsLink(attributes) && (attributes & FileAttributes.Directory) != 0)
                {
                    var current = Directory.GetAccessControl(path, AccessControlSections.Owner | AccessControlSections.Access);
                    if (IsOurs(current))
                    {
                        Directory.SetAccessControl(path, security);
                        return !isNew && current.AreAccessRulesProtected;
                    }
                }
            }

            MoveAside(path);
        }

        throw new NotOursException(path, null);
    }

    private static DirectorySecurity PermissionsFor(bool canUsersRead)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        Allow(security, WellKnownSidType.LocalSystemSid, FileSystemRights.FullControl);
        Allow(security, WellKnownSidType.BuiltinAdministratorsSid, FileSystemRights.FullControl);
        if (canUsersRead)
        {
            Allow(security, WellKnownSidType.BuiltinUsersSid, FileSystemRights.ReadAndExecute);
        }

        return security;
    }

    private static void Allow(DirectorySecurity security, WellKnownSidType who, FileSystemRights rights)
    {
        const InheritanceFlags everythingInIt = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var sid = new SecurityIdentifier(who, null);
        security.AddAccessRule(new FileSystemAccessRule(sid, rights, everythingInIt, PropagationFlags.None, AccessControlType.Allow));
    }

    // a link itself moves, not what it leads to
    private static void MoveAside(string path)
    {
        try
        {
            Directory.Move(path, $"{path}.not-ours-{Guid.NewGuid():N}");
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            throw new NotOursException(path, e);
        }
    }

    // nobody can rename or delete it while this is open. Opens a link itself, not its target
    private static SafeFileHandle? Hold(string path, out FileAttributes attributes, out bool exists)
    {
        const uint readAttributes = 0x80;
        const uint backupSemantics = 0x02000000;
        const uint openLink = 0x00200000;

        attributes = 0;
        var flags = backupSemantics | openLink;
        var handle = CreateFile(path, readAttributes, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, flags, IntPtr.Zero);
        var error = Marshal.GetLastWin32Error();
        exists = !handle.IsInvalid || error is not (FileNotFound or PathNotFound);
        if (!handle.IsInvalid && GetFileInformationByHandle(handle, out var information))
        {
            attributes = (FileAttributes) information.Attributes;
            return handle;
        }

        handle.Dispose();
        return null;
    }

    // older clients kept these where every user could read them
    private static void MoveOldFiles()
    {
        foreach (var name in new[] { "problems.json", "logbook.json", "update.log", "gp-computer.xml", "gp-user.xml" })
        {
            var old = File(name);
            if (!System.IO.File.Exists(old))
            {
                continue;
            }

            try
            {
                if (name.EndsWith(".json", StringComparison.Ordinal) && !System.IO.File.Exists(Kept(name)))
                {
                    // a copy gets the folder's permissions, a moved file keeps its own
                    System.IO.File.Copy(old, Kept(name));
                }

                System.IO.File.Delete(old);
            }
            catch (Exception e) when (Errors.IsNoAccess(e))
            {
                // the installer still writes its log while it starts us, it goes next time
            }
        }
    }

    private static bool IsLink(FileAttributes attributes) => (attributes & FileAttributes.ReparsePoint) != 0;

    private static bool IsOurs(FileSystemSecurity security) =>
        security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
        && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public uint CreatedLow;
        public uint CreatedHigh;
        public uint ReadLow;
        public uint ReadHigh;
        public uint WrittenLow;
        public uint WrittenHigh;
        public uint Volume;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Links;
        public uint IndexHigh;
        public uint IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string name,
        uint access,
        FileShare share,
        IntPtr security,
        FileMode mode,
        uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
}
