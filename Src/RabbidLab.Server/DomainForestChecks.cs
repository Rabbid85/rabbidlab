using static RabbidLab.Server.DomainFilters;

namespace RabbidLab.Server;

/// <summary>the Recycle Bin, LAPS and backups</summary>
internal static class DomainForestChecks
{
    private const int GoodTombstone = 180;

    public static async Task Run(DomainReport report)
    {
        if (report.Config is { } config)
        {
            await report.Try("recycle", "AD Recycle Bin", () => CheckRecycleBin(report, config));
            await report.Try("laps", "LAPS (local admin passwords)", () => CheckLaps(report));
        }

        await report.Try("lapscover", "Computers without a LAPS password", () => CheckLapsCoverage(report));
        await report.Try("backup", "Last AD backup", () => CheckBackup(report));
    }

    private static async Task CheckRecycleBin(DomainReport report, string config)
    {
        var (isOn, tombstone, _) = await DirectoryTools.ReadRecycleSettings(report.Ad.Connection, config, report.Ad.Stop);
        report.Add(new AdSetting
        {
            Key = "recycle",
            Name = "AD Recycle Bin",
            Now = isOn ? "Enabled" : "Disabled",
            Recommended = "Enabled",
            Tone = isOn ? "good" : "warn",
            About = "Deleted users, groups and computers can be restored with all their attributes. Enable it under Recycle Bin.",
        });
        report.Add(new AdSetting
        {
            Key = "tombstone",
            Name = "Tombstone lifetime",
            Now = $"{tombstone} days",
            Recommended = "180 days",
            Tone = tombstone >= GoodTombstone ? "good" : "warn",
            About = "How long Active Directory keeps deleted objects. Backups older than this cannot be restored.",
            Value = tombstone,
        });
    }

    // LAPS leaves its attributes in the schema, so that's where to look
    private static async Task CheckLaps(DomainReport report)
    {
        if (report.Root?.Text("schemaNamingContext") is not { } schema)
        {
            return;
        }

        var rows = await report.Ad.Connection.Find(
            schema,
            "(|(lDAPDisplayName=msLAPS-Password)(lDAPDisplayName=ms-Mcs-AdmPwd))",
            true,
            ["lDAPDisplayName"],
            5,
            report.Ad.Stop);
        var names = rows.Select(row => row.Text("lDAPDisplayName")).ToList();
        var (now, tone) = names switch
        {
            _ when names.Contains("msLAPS-Password") => ("Windows LAPS", "good"),
            _ when names.Contains("ms-Mcs-AdmPwd") => ("Legacy LAPS", "warn"),
            _ => ("Not configured", "bad"),
        };
        report.Add(new AdSetting
        {
            Key = "laps",
            Name = "LAPS (local admin passwords)",
            Now = now,
            Recommended = "Windows LAPS",
            Tone = tone,
            About = "Gives every computer a unique local admin password and rotates it, so one leaked password does not expose every computer.",
        });
    }

    private static async Task CheckLapsCoverage(DomainReport report)
    {
        var computers = $"{Computers}{Enabled}{NotController}";
        var all = await report.Ad.FindAll($"(&{computers})", "cn");
        var without = await report.Find($"(&{computers}(!(msLAPS-PasswordExpirationTime=*))(!(ms-Mcs-AdmPwdExpirationTime=*)))");
        var isCovered = without.Count == 0;
        report.Add(new AdSetting
        {
            Key = "lapscover",
            Name = "Computers without a LAPS password",
            Now = isCovered ? "None" : $"{without.Count} of {all.Count}",
            Recommended = "All computers",
            Tone = without.Count switch
            {
                0 => "good",
                var count when count == all.Count => "bad",
                _ => "warn",
            },
            About = "Without LAPS, one local admin password can unlock every computer.",
            Found = DomainReport.Trim(without),
            Fix = isCovered ? null : "Enable Windows LAPS for these computers with a Group Policy.",
        });
    }

    // a backup signs the domain, that's the only trace it leaves
    private static async Task CheckBackup(DomainReport report)
    {
        var row = await report.Ad.Read(report.Ad.BaseDn, "msDS-ReplAttributeMetaData");
        var signature = row?
            .Texts("msDS-ReplAttributeMetaData")
            .Select(SyncCompare.Attribute)
            .FirstOrDefault(change => change.Name.Equals("dSASignature", StringComparison.OrdinalIgnoreCase));
        int? days = signature is { At.Year: > 1601 } ? (int) (report.Now - signature.At).TotalDays : null;
        report.Add(new AdSetting
        {
            Key = "backup",
            Name = "Last AD backup",
            Now = DomainReport.DescribeDays(days),
            Recommended = "Within 7 days",
            Tone = days switch
            {
                null => "bad",
                <= 7 => "good",
                _ => "warn",
            },
            About = "Without a recent backup, the domain cannot be recovered from ransomware or a bad change.",
            Fix = days is null or > 7
                ? "Back up the system state of a domain controller daily (for example, with Windows Server Backup)."
                : null,
        });
    }
}
