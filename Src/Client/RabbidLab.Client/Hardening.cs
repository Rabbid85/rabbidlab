using System;
using System.IO;
using System.Runtime.Serialization;
using System.Security;
using System.ServiceProcess;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>this computer's security settings as Windows has them, null when one isn't set. The server says what they mean</summary>
[DataContract]
internal sealed class HardeningReport
{
    [DataMember(Name = "checked")] public string Checked { get; set; } = "";
    [DataMember(Name = "smbSigning", EmitDefaultValue = false)] public bool? SmbSigning { get; set; }
    [DataMember(Name = "smb1", EmitDefaultValue = false)] public bool? Smb1 { get; set; }
    [DataMember(Name = "lmLevel", EmitDefaultValue = false)] public int? LmLevel { get; set; }
    [DataMember(Name = "spoolerRunning", EmitDefaultValue = false)] public bool? SpoolerRunning { get; set; }
    [DataMember(Name = "spoolerStart", EmitDefaultValue = false)] public int? SpoolerStart { get; set; }
    [DataMember(Name = "tls10", EmitDefaultValue = false)] public int? Tls10 { get; set; }
    [DataMember(Name = "tls11", EmitDefaultValue = false)] public int? Tls11 { get; set; }
    [DataMember(Name = "etypes", EmitDefaultValue = false)] public int? Etypes { get; set; }
    [DataMember(Name = "lapsDirectory", EmitDefaultValue = false)] public int? LapsDirectory { get; set; }
    [DataMember(Name = "lapsDsrm", EmitDefaultValue = false)] public int? LapsDsrm { get; set; }
    [DataMember(Name = "lapsLegacy", EmitDefaultValue = false)] public int? LapsLegacy { get; set; }
    [DataMember(Name = "multicast", EmitDefaultValue = false)] public int? Multicast { get; set; }
    [DataMember(Name = "ldapIntegrity", EmitDefaultValue = false)] public int? LdapIntegrity { get; set; }
    [DataMember(Name = "channelBinding", EmitDefaultValue = false)] public int? ChannelBinding { get; set; }
}

/// <summary>reads the security settings, it goes out with the inventory</summary>
internal static class Hardening
{
    private const string Lsa = @"SYSTEM\CurrentControlSet\Control\Lsa";
    private const string Spooler = @"SYSTEM\CurrentControlSet\Services\Spooler";
    private const string DirectoryService = @"SYSTEM\CurrentControlSet\Services\NTDS\Parameters";
    private const string Protocols = @"SYSTEM\CurrentControlSet\Control\SecurityProviders\SCHANNEL\Protocols";
    private const string Kerberos = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\Kerberos\Parameters";
    private const string Laps = @"SOFTWARE\Microsoft\Policies\LAPS";
    private const string OldLaps = @"SOFTWARE\Policies\Microsoft Services\AdmPwd";
    private const string DnsClient = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient";

    public static HardeningReport Read()
    {
        var report = new HardeningReport
        {
            Checked = ClientRegistry.FormatTime(DateTime.UtcNow),
            LmLevel = Number(Lsa, "LmCompatibilityLevel"),
            SpoolerStart = Number(Spooler, "Start"),
            SpoolerRunning = Keeper.StateOf("Spooler") == ServiceControllerStatus.Running,
            Tls10 = Number(Protocols + @"\TLS 1.0\Server", "Enabled"),
            Tls11 = Number(Protocols + @"\TLS 1.1\Server", "Enabled"),
            Etypes = Number(Kerberos, "SupportedEncryptionTypes"),
            LapsDirectory = Number(Laps, "BackupDirectory"),
            LapsDsrm = Number(Laps, "ADBackupDSRMPassword"),
            LapsLegacy = Number(OldLaps, "AdmPwdEnabled"),
            Multicast = Number(DnsClient, "EnableMulticast"),
            LdapIntegrity = Number(DirectoryService, "LDAPServerIntegrity"),
            ChannelBinding = Number(DirectoryService, "LdapEnforceChannelBinding"),
        };

        // null when nothing shares files here
        if (SmbProbe.Read() is { } smb)
        {
            report.SmbSigning = smb.IsSigningRequired;
            report.Smb1 = smb.HasSmb1;
        }

        return report;
    }

    private static int? Number(string path, string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            return key?.GetValue(name) switch
            {
                int number => number,
                long number => (int) number,
                string text when int.TryParse(text, out var number) => number,
                _ => null,
            };
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
