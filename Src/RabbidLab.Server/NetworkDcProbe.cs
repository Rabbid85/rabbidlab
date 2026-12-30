using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>reads the security settings of one DC</summary>
public interface IDcProbe
{
    Task<Dictionary<string, DcValue>> Read(SyncDc dc, AuditLogin login, CancellationToken stop);
}

/// <summary>SMB from port 445 without a sign-in, the spooler and the registry as the service account</summary>
public sealed class NetworkDcProbe : IDcProbe
{
    private const string Error = "error";
    private const int PipeTimeout = 3000;

    private sealed record Key(string Path, string Value);

    private const string Services = @"SYSTEM\CurrentControlSet\Services\";
    private const string Control = @"SYSTEM\CurrentControlSet\Control\";
    private const string Protocols = Control + @"SecurityProviders\SCHANNEL\Protocols\";

    private static readonly Key LdapIntegrity = new(Services + @"NTDS\Parameters", "LDAPServerIntegrity");
    private static readonly Key ChannelBinding = new(Services + @"NTDS\Parameters", "LdapEnforceChannelBinding");
    private static readonly Key LmLevel = new(Control + "Lsa", "LmCompatibilityLevel");
    private static readonly Key SpoolerStart = new(Services + "Spooler", "Start");
    private static readonly Key Tls10 = new(Protocols + @"TLS 1.0\Server", "Enabled");
    private static readonly Key Tls11 = new(Protocols + @"TLS 1.1\Server", "Enabled");
    private static readonly Key Kerberos =
        new(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\Kerberos\Parameters", "SupportedEncryptionTypes");
    private static readonly Key LapsDirectory = new(@"SOFTWARE\Microsoft\Policies\LAPS", "BackupDirectory");
    private static readonly Key LapsDsrm = new(@"SOFTWARE\Microsoft\Policies\LAPS", "ADBackupDSRMPassword");
    private static readonly Key Multicast = new(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast");

    private static readonly Key[] Keys =
        [LdapIntegrity, ChannelBinding, LmLevel, SpoolerStart, Tls10, Tls11, Kerberos, LapsDirectory, LapsDsrm, Multicast];

    /// <summary>for "Remotely accessible registry paths and subpaths", when the service account is no admin on the DCs</summary>
    public static readonly IReadOnlyList<string> RegistryPaths = [.. Keys.Select(key => key.Path).Distinct()];

    public async Task<Dictionary<string, DcValue>> Read(SyncDc dc, AuditLogin login, CancellationToken stop)
    {
        byte[] answer;
        try
        {
            answer = await SmbProbe.Ask(dc.Host, SmbMessages.Smb2Request(), stop);
        }
        catch (SocketException)
        {
            return Unreachable(dc);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return Unreachable(dc);
        }

        var smb1 = await SmbProbe.Ask(dc.Host, SmbMessages.Smb1Request(), stop);
        var values = await Task.Run(() => ReadRest(dc, login), stop);
        values["smb"] = SmbMessages.RequiresSigning(answer) is { } isRequired
            ? DcRules.SmbSigning(isRequired)
            : DcValue.Unread($"{dc.Name} did not answer an SMB2 negotiate.", Error);
        values["smb1"] = DcRules.Smb1(SmbMessages.AcceptsSmb1(smb1));
        return values;
    }

    private static Dictionary<string, DcValue> Unreachable(SyncDc dc) =>
        DcSettingList.AllAs(DcValue.Unread($"{dc.Name} could not be reached on port 445.", "unreachable"));

    private static Dictionary<string, DcValue> ReadRest(SyncDc dc, AuditLogin login)
    {
        if (!OperatingSystem.IsWindows())
        {
            return DcSettingList.AllAs(DcValue.Unread($"The rest is read only when {Product.Title} runs on Windows.", Error));
        }
        return ReadAsServiceAccount(dc, login);
    }

    [SupportedOSPlatform("windows")]
    private static Dictionary<string, DcValue> ReadAsServiceAccount(SyncDc dc, AuditLogin login) => NetworkLogon.Run(
        $@"{login.Domain}\{login.User}",
        login.Password,
        () => ReadValues(dc, login.User),
        $"Windows did not accept the sign-in for {login.User}.");

    [SupportedOSPlatform("windows")]
    private static Dictionary<string, DcValue> ReadValues(SyncDc dc, string user)
    {
        var isSpoolerRunning = SpoolerAnswers(dc.Host);
        var (raw, unread) = ReadRegistry(dc, user);

        DcValue From(Func<DcValue> rule, params Key[] keys) => keys.All(raw.ContainsKey) ? rule() : unread;

        return new Dictionary<string, DcValue>
        {
            ["ldapsign"] = From(() => DcRules.LdapSigning(raw[LdapIntegrity]), LdapIntegrity),
            ["cbt"] = From(() => DcRules.ChannelBinding(raw[ChannelBinding]), ChannelBinding),
            ["ntlm"] = From(() => DcRules.LmLevel(raw[LmLevel]), LmLevel),
            // the pipe is enough to know it runs
            ["spool"] = isSpoolerRunning
                ? DcRules.Spooler(true, null)
                : From(() => DcRules.Spooler(false, raw[SpoolerStart]), SpoolerStart),
            ["tls"] = From(() => DcRules.Tls(raw[Tls10], raw[Tls11]), Tls10, Tls11),
            ["kerb"] = From(() => DcRules.Kerberos(raw[Kerberos]), Kerberos),
            ["laps"] = From(() => DcRules.Laps(raw[LapsDirectory], raw[LapsDsrm]), LapsDirectory, LapsDsrm),
            ["llmnr"] = From(() => DcRules.Llmnr(raw[Multicast]), Multicast),
        };
    }

    // a key we may not open is left out, one that isn't there is null
    [SupportedOSPlatform("windows")]
    private static (Dictionary<Key, object?> Raw, DcValue Unread) ReadRegistry(SyncDc dc, string user)
    {
        var raw = new Dictionary<Key, object?>();
        var denied = DcValue.Unread($"Access denied. {user} cannot read the registry on {dc.Name}.", "denied");
        try
        {
            using var machine = RegistryKey.OpenRemoteBaseKey(RegistryHive.LocalMachine, dc.Host);
            foreach (var key in Keys)
            {
                try
                {
                    using var opened = machine.OpenSubKey(key.Path);
                    raw[key] = opened?.GetValue(key.Value);
                }
                catch (Exception problem) when (IsDenied(problem))
                {
                    // the other keys can still work
                }
            }
            return (raw, denied);
        }
        catch (Exception problem) when (IsDenied(problem))
        {
            return (raw, denied);
        }
        catch (IOException)
        {
            var text = $"The registry on {dc.Name} could not be read. Check that the Remote Registry service is running.";
            return (raw, DcValue.Unread(text, "registry"));
        }
    }

    private static bool IsDenied(Exception problem) => problem is SecurityException or UnauthorizedAccessException;

    // access denied is an answer too
    [SupportedOSPlatform("windows")]
    private static bool SpoolerAnswers(string host)
    {
        using var pipe = new NamedPipeClientStream(host, "spoolss", PipeDirection.InOut);
        try
        {
            pipe.Connect(PipeTimeout);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (Exception problem) when (problem is TimeoutException or IOException)
        {
            return false;
        }
    }
}
