using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Imaging;

/// <summary>makes a Windows that was just put on the disk ready for its first start</summary>
internal sealed class NewWindows(char systemDrive, char windowsDrive, char recoveryDrive)
{
    private readonly string root = windowsDrive + @":\";

    private string Tools => Path.Combine(root, @"Windows\System32");

    public void WriteBootFiles()
    {
        var isUefi = Firmware.IsUefi();
        var arguments = $"{root}Windows /s {systemDrive}: /f {(isUefi ? "UEFI" : "BIOS")}";
        if (isUefi && Firmware.Needs2023BootFiles())
        {
            // Windows PE's own bcdboot, the image's may be too old for /bootex
            var newest = new WindowsTool("bcdboot.exe", arguments + " /bootex");
            if (!newest.Run())
            {
                throw new InvalidOperationException(
                    "This computer starts only what is signed with Microsoft's 2023 certificate, and the Windows in the image has no boot files signed with it. "
                    + $"Update Windows on the reference computer and capture the image again. bcdboot: {newest.LastLine}");
            }

            return;
        }

        var bcdboot = new WindowsTool(Path.Combine(Tools, "bcdboot.exe"), arguments);
        if (!bcdboot.Run())
        {
            throw new InvalidOperationException($"The boot files could not be written: {bcdboot.LastLine}");
        }
    }

    /// <summary>Windows starts without a recovery environment too, so a failure stops nothing</summary>
    public void MoveRecovery()
    {
        var image = Path.Combine(Tools, @"Recovery\Winre.wim");
        if (!File.Exists(image))
        {
            return;
        }

        try
        {
            var folder = Directory.CreateDirectory(recoveryDrive + @":\Recovery\WindowsRE").FullName;
            File.SetAttributes(image, FileAttributes.Normal);
            File.Copy(image, Path.Combine(folder, "Winre.wim"), overwrite: true);
            new WindowsTool(Path.Combine(Tools, "reagentc.exe"), $"/setreimage /path {folder} /target {root}Windows").Run();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // it stays in the Windows folder
        }
    }

    public void CheckForClient()
    {
        if (!File.Exists(Path.Combine(root, @"Program Files\Rabbid Lab Client\RabbidLab-Client.exe")))
        {
            throw new InvalidOperationException(
                "The image has no Rabbid Lab client in it, so this computer cannot connect. Capture the image from a computer with the client.");
        }
    }

    public void SetName(string computer)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, @"Windows\Panther\Unattend")).FullName;
        File.WriteAllText(Path.Combine(folder, "Unattend.xml"), InstallPlan.Unattend(computer), new UTF8Encoding(false));
    }

    /// <summary>tells the client in the image its server, and the token it joins with instead of waiting for approval</summary>
    public void ConnectClient(string server, string certificateKey, string token)
    {
        using var hive = SoftwareHive.Load(root)
            ?? throw new InvalidOperationException("The registry of the new Windows could not be opened.");
        using var client = Registry.LocalMachine.CreateSubKey($@"{SoftwareHive.Name}\Rabbid Lab\Client");
        client.SetValue("Server", server);
        client.SetValue("CertificateFingerprint", certificateKey);
        client.DeleteSubKeyTree("Install", throwOnMissingSubKey: false);
        using var install = client.CreateSubKey("Install", RegistryKeyPermissionCheck.ReadWriteSubTree, OnlyAdministrators());
        install.SetValue("Ticket", token);
    }

    private static RegistrySecurity OnlyAdministrators()
    {
        var security = new RegistrySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        WellKnownSidType[] allowed = [WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid];
        foreach (var account in allowed)
        {
            security.AddAccessRule(new RegistryAccessRule(
                new SecurityIdentifier(account, null),
                RegistryRights.FullControl,
                InheritanceFlags.ContainerInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return security;
    }
}
