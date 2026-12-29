using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

/// <summary>pieces of LDAP filters the domain checks share</summary>
internal static class DomainFilters
{
    public const string People = "(objectCategory=person)(objectClass=user)";
    public const string Computers = "(objectCategory=computer)";
    public const string Enabled = "(!(userAccountControl:1.2.840.113556.1.4.803:=2))";
    public const string Admins = $"{People}{Enabled}(adminCount=1)(!(sAMAccountName=krbtgt))";

    public static readonly string Controller = HasFlag(DomainController);
    public static readonly string NotController = $"(!{Controller})";

    public static string HasFlag(int flag) => $"(userAccountControl:1.2.840.113556.1.4.803:={flag})";
}
