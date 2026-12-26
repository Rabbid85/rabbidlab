using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>Where the server is: Group Policy first (Software\Policies\Rabbid Lab\Client), then what the MSI or Connect saved (SERVER and FINGERPRINT in Software\Rabbid Lab\Client).</summary>
internal sealed class Settings
{
    public const string PolicyKey = @"SOFTWARE\Policies\Rabbid Lab\Client";
    public const string InstalledKey = @"SOFTWARE\Rabbid Lab\Client";

    /// <summary>The server's address, such as https://rabbidlab.amw.com:8420, without a slash at the end. Always https://.</summary>
    public string? Server { get; private set; }

    /// <summary>The address this computer is set to when it isn't https://. Nothing is sent to it, and Server is null.</summary>
    public string? Plain { get; private set; }

    public const string PlainNote = "This computer is set to a server address that starts with http://. The client connects only over https://. Connect it again with the server's https:// address.";

    /// <summary>https only: over http the scripts, client updates and the secret would be sent in clear.</summary>
    public static bool Https(string server) => server.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The SHA-256 fingerprint of the server's HTTPS certificate: when set, the only certificate the client accepts.</summary>
    public string? Fingerprint { get; private set; }

    /// <summary>The server Group Policy sets, which nothing on the computer can change; null when it doesn't.</summary>
    public string? PolicyServer { get; private set; }

    /// <summary>Whether the server may make and change this computer's Windows accounts. Group Policy can turn it off.</summary>
    public bool AccountChanges { get; private set; } = true;

    /// <summary>Whether the server may run scripts and actions on this computer: jobs (Jobs.cs) and the live tools that change something (Orders.Changes). Group Policy can turn it off.</summary>
    public bool Scripts { get; private set; } = true;

    /// <summary>Quiet: no tray icon or messages. Group Policy only. The MSI's QUIET=1 no longer hides anything: the icon always shows.</summary>
    public bool Quiet { get; private set; }

    public static Settings Read()
    {
        var s = new Settings();
        string? policyFingerprint = null, installedServer = null, installedFingerprint = null, policyServerKey = null;
        int? policyQuiet = null;
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using (var policy = machine.OpenSubKey(PolicyKey))
        {
            if (policy is not null)
            {
                s.PolicyServer = Text(policy, "Server")?.TrimEnd('/');
                policyFingerprint = CleanFingerprint(Text(policy, "CertificateFingerprint"));
                s.AccountChanges = policy.GetValue("AllowAccountChanges") is not int allowed || allowed != 0;
                s.Scripts = policy.GetValue("AllowScripts") is not int scripts || scripts != 0;
                policyQuiet = policy.GetValue("Quiet") as int?;
            }
        }
        using (var installed = machine.OpenSubKey(InstalledKey))
        {
            if (installed is not null)
            {
                installedServer = Text(installed, "Server")?.TrimEnd('/');
                installedFingerprint = CleanFingerprint(Text(installed, FingerprintValue));
                policyServerKey = Text(installed, PolicyServerValue);
            }
        }
        s.Quiet = policyQuiet is int q && q != 0;
#if DEBUG
        // Trying it out without installing, in a debug build only: the same from environment variables.
        var tryingOut = installedServer is null;
        // They win over the computer's own, so a build being checked never talks to the real server.
        if (Environment.GetEnvironmentVariable("RABBIDLAB_SERVER") is { Length: > 0 } trying)
        {
            (tryingOut, s.PolicyServer, policyFingerprint) = (true, null, null);
            installedServer = trying.TrimEnd('/');
            installedFingerprint = CleanFingerprint(Environment.GetEnvironmentVariable("RABBIDLAB_FINGERPRINT"));
        }
#endif
        s.Server = s.PolicyServer ?? installedServer;
        // The installer's fingerprint belongs to the installer's server, not to another one Group Policy picks.
        var sameServer = s.PolicyServer is null || string.Equals(s.PolicyServer, installedServer, StringComparison.OrdinalIgnoreCase);
        s.Fingerprint = policyFingerprint ?? (sameServer ? installedFingerprint : Learned(policyServerKey, s.PolicyServer!));
        // Where this server's key is kept: nowhere when Group Policy sets the fingerprint.
        s.pinAt = policyFingerprint is not null || s.Server is null ? null : sameServer ? FingerprintValue : PolicyServerValue;
#if DEBUG
        if (tryingOut && s.PolicyServer is null)
        {
            s.pinAt = null;
        }
#endif
        if (s.Server is not null && !Https(s.Server))
        {
            (s.Plain, s.Server) = (s.Server, null);
        }
        return s;
    }

    private const string FingerprintValue = "CertificateFingerprint";

    // The key pinned for a Group Policy server that isn't the installer's: "server key".
    private const string PolicyServerValue = "PolicyServerKey";

    // The registry value this server's pin goes in; null when only Group Policy may set it.
    private string? pinAt;

    /// <summary>Stores a new key the server vouched for (Vouch), replacing the stored one. Not when the fingerprint comes from Group Policy. Returns whether it was stored.</summary>
    public bool Repin(string key) => Store(key);

    /// <summary>Pins the server's key once a check-in got through: in place of the certificate, so the server can reissue its cert, and on a computer joined without a fingerprint, so no other certificate Windows trusts is taken after. The second only when the key is the server's own (serversOwn), not a proxy's in front of it. Returns whether anything changed.</summary>
    public bool KeepKey(string? key, string? serversOwn)
    {
        if (key is null || string.Equals(key, Fingerprint, StringComparison.OrdinalIgnoreCase)
            || (Fingerprint is null && !string.Equals(key, serversOwn, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        return Store(key);
    }

    private bool Store(string key)
    {
        if (pinAt is null || Server is null)
        {
            return false;
        }
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var installed = machine.OpenSubKey(InstalledKey, writable: true);
            if (installed is null)
            {
                return false;
            }
            installed.SetValue(pinAt, pinAt == PolicyServerValue ? $"{Server} {key}" : key);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false; // not the service: it does this at its next round
        }
    }

    // The key kept for Group Policy's server, when it was kept for that same address.
    private static string? Learned(string? kept, string server)
    {
        var parts = kept?.Split(' ');
        return parts is { Length: 2 } && string.Equals(parts[0], server, StringComparison.OrdinalIgnoreCase) ? CleanFingerprint(parts[1]) : null;
    }

    /// <summary>What the console's download has in its file name after the version: @address@port and optionally @key fingerprint, e.g. RabbidLab-Client-1.1.439@rabbidlab.amw.com@8420@AB12....msi (written by ClientFiles.DownloadName). Always https.</summary>
    public const string Named = @"@([A-Za-z0-9.-]{1,253})@(\d{1,5})(?:@([0-9A-Fa-f]{64}))?(?=[ .(\[]|$)";

    /// <summary>The server and fingerprint in an installer's file name, or null when it names none.</summary>
    public static (string Server, string? Fingerprint)? FromName(string? package)
    {
        var name = package is null ? "" : package.Substring(package.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        var m = System.Text.RegularExpressions.Regex.Match(name, Named);
        if (!m.Success || !int.TryParse(m.Groups[2].Value, out var port) || port is < 1 or > 65535 || Uri.CheckHostName(m.Groups[1].Value) == UriHostNameType.Unknown)
        {
            return null;
        }
        var host = m.Groups[1].Value.ToLowerInvariant();
        return ($"https://{host}{(port == 443 ? "" : $":{port}")}", m.Groups[3].Success ? m.Groups[3].Value.ToUpperInvariant() : null);
    }

    /// <summary>At service start: a computer with no server adopts the one named in its installer's file name (the MSI leaves it in Package). A computer that already has a server is never moved by a file name. Returns whether it adopted one.</summary>
    public static bool Adopt()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var installed = machine.OpenSubKey(InstalledKey, writable: true);
            if (installed?.GetValue("Package") is not string package)
            {
                return false;
            }
            installed.DeleteValue("Package", throwOnMissingValue: false); // read once
            using var policy = machine.OpenSubKey(PolicyKey);
            if (Text(installed, "Server") is not null || (policy is not null && Text(policy, "Server") is not null) || FromName(package) is not { } named)
            {
                return false;
            }
            installed.SetValue("Server", named.Server);
            installed.SetValue("CertificateFingerprint", named.Fingerprint ?? "");
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false; // not the service
        }
    }

    /// <summary>A fingerprint as 64 capitals and digits, however it was typed; null when there's none.</summary>
    public static string? CleanFingerprint(string? value)
    {
        var clean = value?.Replace(":", "").Replace(" ", "").Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(clean) ? null : clean;
    }

    private static string? Text(RegistryKey key, string name) => key.GetValue(name) is string v && v.Trim().Length > 0 ? v.Trim() : null;
}

/// <summary>Something another account put where one of the client's folders goes couldn't be moved aside.</summary>
internal sealed class NotOursException : IOException
{
    public NotOursException(string path, Exception? inner) : base($"{path} was made by another account and can't be moved aside.", inner)
    {
    }
}

/// <summary>Client data folder: %ProgramData%\Rabbid Lab Client (RABBIDLAB_CLIENT_DATA in a debug build). Writable by SYSTEM and admins; readable by everyone (the tray reads status.json).</summary>
internal static class Folder
{
#if DEBUG
    private static readonly string? Override = Environment.GetEnvironmentVariable("RABBIDLAB_CLIENT_DATA");
#else
    // The client that ships never takes its folder from the environment.
    private static readonly string? Override = null;
#endif

    /// <summary>Run from a folder of your own, without installing (a debug build): its permissions are left alone.</summary>
    public static bool TryingOut => Override is not null;

    public static string Data { get; } = Override
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Rabbid Lab Client");

    /// <summary>Downloaded updates, which only SYSTEM and administrators can open.</summary>
    public static string Updates => Path.Combine(Data, "Updates");

    /// <summary>The scripts of jobs while they run, which only SYSTEM and administrators can open.</summary>
    public static string Jobs => Path.Combine(Data, "Jobs");

    /// <summary>What only the service reads: the errors it has to tell, Group Policy's results, the installer's log.</summary>
    public static string Service => Path.Combine(Data, "Service");

    public static string File(string name) => Path.Combine(Data, name);

    /// <summary>A file of the service's own, which only SYSTEM and administrators can open.</summary>
    public static string Kept(string name) => Path.Combine(Service, name);

    /// <summary>Creates the folders and sets ACLs: SYSTEM and Administrators full, Users read; Updates, Jobs and Service without Users. Run by the service and --check-in, never the tray. False if something planted there won't move: then nothing is read or written.</summary>
    public static bool Secure()
    {
        try
        {
            if (Override is not null)
            {
                foreach (var folder in new[] { Updates, Jobs, Service })
                {
                    Directory.CreateDirectory(folder);
                }
                return true;
            }
            // Already locked: only SYSTEM and administrators could have written here, so everything in it stays.
            if (!Make(Data, usersRead: true))
            {
                // The folder was open until now: files and links a standard user put there aren't the client's.
                foreach (var file in Directory.GetFiles(Data))
                {
                    if (Linked(System.IO.File.GetAttributes(file)) || !Ours(System.IO.File.GetAccessControl(file, AccessControlSections.Owner)))
                    {
                        System.IO.File.Delete(file);
                    }
                }
            }
            foreach (var folder in new[] { Updates, Jobs, Service })
            {
                Make(folder, usersRead: false);
            }
            // A script left by a job that was cut short (the computer restarted, say).
            foreach (var left in Directory.GetFiles(Jobs))
            {
                System.IO.File.Delete(left);
            }
            Gather();
            return true;
        }
        catch (NotOursException)
        {
            return false;
        }
        catch (Exception)
        {
            // Not an administrator, or Windows refused: the service starts anyway, and needs the folder to be there.
            try
            {
                Directory.CreateDirectory(Updates);
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                // Whatever writes there next says why it can't.
            }
            return true;
        }
    }

    /// <summary>Makes sure the path is a real folder owned by SYSTEM or Administrators with the client's ACL. Anything else (link, file, another account's folder) is renamed aside, never followed. Returns whether it was already right.</summary>
    private static bool Make(string path, bool usersRead)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        }
        if (usersRead)
        {
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        }
        var made = false;
        for (var tries = 0; tries < 4; tries++)
        {
            using (var held = Hold(path, out var attributes, out var there))
            {
                if (held is not null && !Linked(attributes) && (attributes & FileAttributes.Directory) != 0)
                {
                    var now = Directory.GetAccessControl(path, AccessControlSections.Owner | AccessControlSections.Access);
                    if (Ours(now))
                    {
                        Directory.SetAccessControl(path, security);
                        return !made && now.AreAccessRulesProtected;
                    }
                }
                else if (!there)
                {
                    // Made with its permissions already on it; looked at again, in case something got there first.
                    Directory.CreateDirectory(path, security);
                    made = true;
                    continue;
                }
            }
            try
            {
                Directory.Move(path, $"{path}.not-ours-{Guid.NewGuid():N}"); // a file or a folder, and a link itself, not where it leads
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new NotOursException(path, e);
            }
        }
        throw new NotOursException(path, null);
    }

    // Opens whatever is at the path (a link itself, not its target) so it can't be renamed or deleted while held. Null if it can't be opened; there says whether anything exists.
    private static SafeFileHandle? Hold(string path, out FileAttributes attributes, out bool there)
    {
        const uint readAttributes = 0x80, backupSemantics = 0x02000000, openLink = 0x00200000;
        attributes = 0;
        var handle = CreateFile(path, readAttributes, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, backupSemantics | openLink, IntPtr.Zero);
        var error = Marshal.GetLastWin32Error();
        there = !handle.IsInvalid || error is not (2 or 3); // not "file not found" or "path not found"
        if (!handle.IsInvalid && GetFileInformationByHandle(handle, out var facts))
        {
            attributes = (FileAttributes) facts.Attributes;
            return handle;
        }
        handle.Dispose();
        return null;
    }

    // Move files that used to be world-readable (before 1.1.435; the log before 1.1.453) into the service's own folder (Kept): pending errors and the log move, the rest are rewritten there.
    private static void Gather()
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
                if (name is "problems.json" or "logbook.json" && !System.IO.File.Exists(Kept(name)))
                {
                    System.IO.File.Copy(old, Kept(name)); // a copy takes the Service folder's permissions; a moved file keeps its own
                }
                System.IO.File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still open: the installer writes its log while it starts this service. It goes the next time.
            }
        }
    }

    private static bool Linked(FileAttributes attributes) => (attributes & FileAttributes.ReparsePoint) != 0;

    /// <summary>Whether SYSTEM or the Administrators group owns it.</summary>
    private static bool Ours(FileSystemSecurity security) =>
        security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
        && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

    [StructLayout(LayoutKind.Sequential)]
    private struct FileFacts
    {
        public uint Attributes, Created1, Created2, Read1, Read2, Written1, Written2, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileFacts facts);
}
