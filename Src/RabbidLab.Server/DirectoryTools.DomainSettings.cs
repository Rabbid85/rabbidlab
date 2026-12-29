using System.Globalization;
using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    /// <summary>tests put their own in</summary>
    public ISysvol Sysvol { get; set; } = new WindowsSysvol();

    public async Task<List<AdSetting>> DomainSettings(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var root = await ad.Read(
            "",
            "configurationNamingContext",
            "schemaNamingContext",
            "domainFunctionality",
            "forestFunctionality",
            "rootDomainNamingContext");
        var domain = await ad.Read(ad.BaseDn, DomainPolicyChecks.Attributes);
        if (domain is null)
        {
            return
            [
                new AdSetting
                {
                    Key = "policy",
                    Area = "Passwords",
                    Name = "Password policy",
                    Now = "Could not be read",
                    Tone = "unknown",
                    About = "The service account could not read the domain object.",
                },
            ];
        }

        var report = new DomainReport(ad, domain, root);
        await DomainPolicyChecks.Run(report);
        await DomainAccountChecks.Run(report);
        await DomainForestChecks.Run(report);
        await DomainControllerChecks.Run(report);
        await DomainCertificateChecks.Run(report);
        await DomainTrustChecks.Run(report);
        await DomainDnsChecks.Run(report);
        return report.Finish();
    }

    public async Task<List<AdSetting>> SetDomainSetting(
        string key,
        string value,
        string username,
        string password,
        CancellationToken stop)
    {
        var domain = GetSetup().Domain!;
        var edit = DomainCatalog.EditOf(key) ?? throw new ToolProblem("This setting cannot be changed here.");
        var number = edit.Read(value);
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            throw new ToolProblem("Sign in as a domain admin to change this setting. These credentials are used once and are not stored.");
        }

        var admin = username.Trim();
        using var ldap = await SignInAs(domain, admin, password, stop);
        try
        {
            switch (key)
            {
                case "quota":
                    await SetNumber(ldap, ldap.BaseDn, "ms-DS-MachineAccountQuota", number, stop);
                    break;
                case "guest":
                    await SetGuest(ldap, number == 1, stop);
                    break;
                case "tombstone":
                    var config = await ldap.ReadConfigDn(stop)
                        ?? throw new ToolProblem("Active Directory did not return its configuration partition.");
                    await SetNumber(ldap, $"{DirectoryService},{config}", "tombstoneLifetime", number, stop);
                    break;
                default:
                    await new PasswordPolicyEdit(ldap, Sysvol, admin, password).Set(key, number, stop);
                    break;
            }
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code == LdapRefused.InsufficientRights
                ? $"Access denied. {Ldap.Account(username)} does not have permission to change this setting. This requires {WhoCanChange(key)}."
                : $"Active Directory returned an error: {e.Message}");
        }

        return await DomainSettings(stop);
    }

    private static string WhoCanChange(string key) => key == "tombstone" ? "an Enterprise Admin" : "a Domain Admin";

    private static Task SetNumber(
        ILdap ldap,
        string dn,
        string attribute,
        long number,
        CancellationToken stop) =>
        ldap.Modify(dn, [new LdapMod(LdapChange.Replace, attribute, number.ToString(CultureInfo.InvariantCulture))], stop);

    private static async Task SetGuest(ILdap ldap, bool isOn, CancellationToken stop)
    {
        var domain = await ldap.Read(ldap.BaseDn, ["objectSid"], stop);
        var sid = SidText(domain?.Bytes("objectSid")) ?? throw new ToolProblem("Active Directory did not return the domain SID.");
        var guest = await ldap.FindFirst($"(objectSid={sid}-501)", ["userAccountControl"], stop)
            ?? throw new ToolProblem("The Guest account was not found.");
        var flags = guest.Number("userAccountControl") ?? (NormalAccount | Disabled);
        await SetNumber(ldap, guest.Dn, "userAccountControl", isOn ? flags & ~Disabled : flags | Disabled, stop);
    }
}
