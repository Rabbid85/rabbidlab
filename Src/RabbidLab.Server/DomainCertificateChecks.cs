namespace RabbidLab.Server;

/// <summary>certificate templates anybody could use to become an admin</summary>
internal static class DomainCertificateChecks
{
    private const string AnyPurpose = "2.5.29.37.0";

    // client authentication, PKINIT, smart card sign-in
    private static readonly HashSet<string> SignInPurposes =
    [
        "1.3.6.1.5.5.7.3.2",
        "1.3.6.1.5.2.3.4",
        "1.3.6.1.4.1.311.20.2.2",
        AnyPurpose,
    ];

    public static async Task Run(DomainReport report)
    {
        if (report.Config is { } config)
        {
            await report.Try("adcs", "Certificates (AD CS)", () => Check(report, $"CN=Public Key Services,CN=Services,{config}"));
        }
    }

    private static async Task Check(DomainReport report, string container)
    {
        var authorities = await report.Ad.Connection.Find(
            $"CN=Enrollment Services,{container}",
            "(objectClass=pKIEnrollmentService)",
            true,
            ["cn", "certificateTemplates"],
            50,
            report.Ad.Stop);
        var setting = new AdSetting
        {
            Key = "adcs",
            Name = "Certificates (AD CS)",
            Now = "Not installed",
            Tone = "info",
            About = "No certificate authority is published in Active Directory, so there are no templates to check.",
        };
        if (authorities.Count == 0)
        {
            report.Add(setting);
            return;
        }

        report.Add(setting with
        {
            Now = PlainText.Count(authorities.Count, "certificate authority", "certificate authorities"),
            Tone = "good",
            About = "Certificate templates are checked below.",
        });
        AddTemplates(report, await FindOpenTemplates(report, container, authorities));
    }

    // only the ones a CA hands out without asking anybody
    private static async Task<List<CertificateTemplate>> FindOpenTemplates(
        DomainReport report,
        string container,
        List<LdapRow> authorities)
    {
        var issuers = authorities
            .SelectMany(authority => authority.Texts("certificateTemplates").Select(name => (Name: name, Ca: authority.Text("cn") ?? "")))
            .ToLookup(template => template.Name, template => template.Ca, StringComparer.OrdinalIgnoreCase);
        var rows = await report.Ad.Connection.Find(
            $"CN=Certificate Templates,{container}",
            "(objectClass=pKICertificateTemplate)",
            true,
            ["cn", "msPKI-Certificate-Name-Flag", "pKIExtendedKeyUsage", "msPKI-Enrollment-Flag", "msPKI-RA-Signature"],
            Ldap.PageSize,
            report.Ad.Stop);
        return
        [
            .. rows
                .Select(row => ToTemplate(row, issuers[row.Text("cn") ?? ""]))
                .Where(template => template.IsIssued && !template.NeedsApproval),
        ];
    }

    private static CertificateTemplate ToTemplate(LdapRow row, IEnumerable<string> issuers)
    {
        var approvalFlag = (row.Number("msPKI-Enrollment-Flag") ?? 0) & 2;
        var signatures = row.Number("msPKI-RA-Signature") ?? 0;
        var purposes = row.Texts("pKIExtendedKeyUsage").ToList();
        return new CertificateTemplate(
            new AdMember(row.Dn, row.Text("cn") ?? Ldap.Name(row.Dn), "cert", null, $"Issued by {string.Join(", ", issuers)}"),
            IsIssued: issuers.Any(),
            NeedsApproval: approvalFlag != 0 || signatures != 0,
            NamesItself: ((row.Number("msPKI-Certificate-Name-Flag") ?? 0) & 1) != 0,
            IsForSignIn: purposes.Count == 0 || purposes.Any(SignInPurposes.Contains),
            IsForAnything: purposes.Count == 0 || purposes.Contains(AnyPurpose));
    }

    private static void AddTemplates(DomainReport report, List<CertificateTemplate> templates)
    {
        report.AddFound(
            new DomainCheck
            {
                Key = "esc1",
                Name = "Templates where the requester supplies the subject",
                One = "template",
                Many = "templates",
                Recommended = "None for sign-in certificates",
                About = "If ordinary users can enroll, any user can obtain a certificate as a Domain Admin (ESC1).",
                Fix = "Clear \"Supply in the request\", or require CA certificate manager approval. Review enrollment permissions.",
                Tone = "warn",
            },
            [.. templates.Where(template => template.NamesItself && template.IsForSignIn).Select(template => template.Row)]);
        report.AddFound(
            new DomainCheck
            {
                Key = "anypurpose",
                Name = "Any-purpose templates",
                One = "template",
                Many = "templates",
                Recommended = "None",
                About = "An any-purpose certificate can be used to sign in as the account it names.",
                Fix = "Limit the template to the purposes it needs, or require approval.",
                Tone = "warn",
            },
            [.. templates.Where(template => template.IsForAnything).Select(template => template.Row)]);
    }

    // NamesItself is the bad one, whoever asks can write any name on it
    private sealed record CertificateTemplate(
        AdMember Row,
        bool IsIssued,
        bool NeedsApproval,
        bool NamesItself,
        bool IsForSignIn,
        bool IsForAnything);
}
