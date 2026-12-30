using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>tells if an inventory changed since the last one, so it's only sent when it did</summary>
internal static class InventoryFingerprint
{
    /// <summary>free space isn't in it: that changes all day, and every check-in sends it anyway</summary>
    public static string Of(InventoryReport report)
    {
        // hashed twice, the saved one of older clients is
        return Hash(BitConverter.ToString(HashOf(TextOf(report))));
    }

    private static string Hash(string text) => BitConverter.ToString(HashOf(text)).Replace("-", "");

    private static byte[] HashOf(string text)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(text));
    }

    private static string TextOf(InventoryReport report)
    {
        var text = new StringBuilder();
        text.Append($"{report.Manufacturer}|{report.Model}|{report.Serial}|{report.Processor}|{report.Memory}|{report.FastStartup}");
        text.Append($"|{report.Started}|{report.RestartNeeded}|{report.MissingChecked}");
        foreach (var disk in report.Disks)
        {
            text.Append($"|{disk.Name}:{disk.Total}");
        }

        foreach (var program in report.Software)
        {
            text.Append($"|{program.Name}:{program.Version}");
        }

        foreach (var update in report.Updates.Concat(report.Missing))
        {
            text.Append($"|{update.Kb}:{update.Title}");
        }

        foreach (var admin in report.Admins ?? new List<WindowsMember>())
        {
            text.Append($"|a:{admin.Sid ?? admin.Name}");
        }

        foreach (var account in report.Locals ?? new List<WindowsAccount>())
        {
            text.Append($"|l:{account.Name}:{account.Enabled}:{account.NeverExpires}");
        }

        foreach (var printer in report.Printers ?? new List<PrinterReport>())
        {
            text.Append($"|p:{printer.Name}:{printer.Port}:{printer.Driver}:{printer.Offline}");
        }

        text.Append($"|d:{string.Join(",", report.PrinterDrivers ?? new List<string>())}");
        foreach (var card in report.Nics ?? new List<NicReport>())
        {
            text.Append($"|n:{card.Mac}:{card.Ip}:{card.Up}:{card.Wake}:{card.WakeOff}");
        }

        foreach (var entry in report.History ?? new List<HistoryReport>())
        {
            text.Append($"|h:{entry.Title}:{entry.Result}");
        }

        text.Append($"|g:{report.GroupPolicy?.Checked}");
        text.Append($"|v:{report.Antivirus}:{report.BitLocker}");
        if (report.Hardening is not null)
        {
            text.Append($"|s:{TextOf(report.Hardening)}");
        }

        return text.ToString();
    }

    // the settings only, not when they were read
    private static string TextOf(HardeningReport hardening) => string.Join(",", new object?[]
    {
        hardening.SmbSigning,
        hardening.Smb1,
        hardening.LmLevel,
        hardening.SpoolerRunning,
        hardening.SpoolerStart,
        hardening.Tls10,
        hardening.Tls11,
        hardening.Etypes,
        hardening.LapsDirectory,
        hardening.LapsDsrm,
        hardening.LapsLegacy,
        hardening.Multicast,
        hardening.LdapIntegrity,
        hardening.ChannelBinding,
    });
}
