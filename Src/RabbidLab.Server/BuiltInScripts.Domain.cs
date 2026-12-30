namespace RabbidLab.Server;

public static partial class BuiltInScripts
{
    // stops on a computer that is not in a domain
    private const string FindDomain = """
        $cs = Get-CimInstance Win32_ComputerSystem
        if (-not $cs.PartOfDomain) { "$env:COMPUTERNAME isn't in a domain (workgroup $($cs.Domain))."; exit 1 }
        $domain = $cs.Domain
        """;

    private const string SecureChannel = """
        $ok = Test-ComputerSecureChannel -ErrorAction SilentlyContinue
        "Secure channel to ${domain}: $(if ($ok) { 'healthy' } else { 'BROKEN' })"
        & nltest.exe "/sc_query:$domain"
        """;

    private static BuiltIn[] DomainScripts =>
    [
        new("gpupdate", "Update Group Policy")
        {
            About = "Applies Group Policy now.",
            Language = DeviceScripts.Command,
            Minutes = 5,
            Body = "gpupdate /force /wait:120",
        },
        new("secure-channel", "Domain trust (secure channel)")
        {
            About = "Tests the computer's secure channel with the domain, using Test-ComputerSecureChannel and nltest. The "
                + "job fails if the secure channel is broken.",
            Options = [Pick("broken", "If it is broken", ["Only report it", "Repair it"])],
            Body = $$"""
                {{FindDomain}}
                {{SecureChannel}}
                if (-not $ok -and $broken -eq 'Repair it') {
                    & nltest.exe "/sc_reset:$domain"
                    $ok = Test-ComputerSecureChannel -ErrorAction SilentlyContinue
                    "After the repair: $(if ($ok) { 'healthy' } else { 'still broken. Join the computer to the domain again.' })"
                }
                if (-not $ok) { exit 1 }
                """,
        },
        new("find-dc", "Domain controller in use")
        {
            About = "Shows the domain controller and site this computer uses, from nltest /dsgetdc. Read-only.",
            Body = $$"""
                {{FindDomain}}
                & nltest.exe "/dsgetdc:$domain"
                ''
                & nltest.exe /dsgetsite
                """,
        },
        new("dc-list", "List domain controllers")
        {
            About = "Lists each domain controller in the domain with its site and roles, from nltest /dclist. Read-only.",
            Body = $$"""
                {{FindDomain}}
                & nltest.exe "/dclist:$domain"
                """,
        },
        new("domain-trusts", "Domain trusts")
        {
            About = "Lists the domain's trust relationships, from nltest /domain_trusts /all_trusts. Read-only.",
            Language = DeviceScripts.Command,
            Body = "nltest /domain_trusts /all_trusts",
        },
        new("whoami", "Script run-as account")
        {
            About = "Shows the account that scripts run as on this computer (SYSTEM), with its groups and privileges, from "
                + "whoami. Read-only.",
            Language = DeviceScripts.Command,
            Body = @"%SystemRoot%\System32\whoami.exe /user /groups /priv",
        },
        new("domain-report", "Domain report")
        {
            About = "Runs all domain checks: secure channel, domain controller and site, domain controller list, trusts, and "
                + "the script run-as account. Read-only.",
            Minutes = 10,
            Body = $$"""
                {{FindDomain}}
                "== $env:COMPUTERNAME in $domain"
                ''
                '== Secure channel'
                {{SecureChannel}}
                ''
                '== Domain controller it uses'
                & nltest.exe "/dsgetdc:$domain"
                & nltest.exe /dsgetsite
                ''
                '== Every domain controller'
                & nltest.exe "/dclist:$domain"
                ''
                '== Trusts'
                & nltest.exe /domain_trusts /all_trusts
                ''
                '== Account scripts run as'
                & "$env:SystemRoot\System32\whoami.exe" /user /groups /priv
                if (-not $ok) { exit 1 }
                """,
        },
    ];
}
