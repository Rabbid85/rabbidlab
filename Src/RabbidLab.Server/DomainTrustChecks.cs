namespace RabbidLab.Server;

/// <summary>other domains this one trusts</summary>
internal static class DomainTrustChecks
{
    // quarantined or forest transitive, both filter SIDs
    private const int FilteringBits = 0xC;
    private const int UnusedDays = 45;

    public static Task Run(DomainReport report) => report.Try("trusts", "Trusts", () => Check(report));

    private static async Task Check(DomainReport report)
    {
        var trusts = await report.Ad.Connection.Find(
            $"CN=System,{report.Ad.BaseDn}",
            "(objectClass=trustedDomain)",
            true,
            ["cn", "trustAttributes", "whenChanged"],
            50,
            report.Ad.Stop);
        var isRisky = trusts.Any(trust => !IsFiltered(trust) || IsUnused(report, trust));
        report.Add(new AdSetting
        {
            Key = "trusts",
            Name = "Trusts",
            Now = trusts.Count == 0 ? "None" : PlainText.Count(trusts.Count, "trust", "trusts"),
            Recommended = "Only required trusts, with SID filtering",
            Tone = isRisky ? "warn" : "good",
            About = "Each trust is a path in from another domain. Review trusts unused for 45 days or without SID filtering.",
            Found = [.. trusts.Select(trust => ToFound(report, trust))],
            Fix = isRisky ? "Remove unneeded trusts and enable SID filtering (netdom trust /quarantine)." : null,
        });
    }

    private static AdMember ToFound(DomainReport report, LdapRow trust)
    {
        var filtering = IsFiltered(trust) ? "SID filtering enabled" : "SID filtering disabled";
        var unused = IsUnused(report, trust) ? "; unused for 45+ days" : "";
        return new AdMember(trust.Dn, trust.Text("cn") ?? Ldap.Name(trust.Dn), "trust", null, filtering + unused);
    }

    private static bool IsFiltered(LdapRow trust) => ((trust.Number("trustAttributes") ?? 0) & FilteringBits) != 0;

    // both sides change the trust password every 30 days while it's in use
    private static bool IsUnused(DomainReport report, LdapRow trust) =>
        DirectoryTools.ReadTime(trust.Text("whenChanged")) is { } changed && (report.Now - changed).TotalDays > UnusedDays;
}
