using Novell.Directory.Ldap;
using RabbidLab.Server;
using Protocols = System.DirectoryServices.Protocols;

namespace RabbidLab.Tests;

/// <summary>both LDAP connections, against a server that stops at 1,000 like AD does</summary>
public sealed class LdapPagingTests : IDisposable
{
    private const string BaseDn = "DC=contoso,DC=com";
    private const int Computers = 2500;

    private readonly FakeLdapServer server = new(Computers);

    public static TheoryData<bool> Connections => OperatingSystem.IsWindows() ? [true, false] : [false];

    private static CancellationToken Stop => CancellationToken.None;

    public void Dispose() => server.Dispose();

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task The_whole_domain_is_read_in_pages(bool isWindows)
    {
        using var ldap = await Connect(isWindows);
        var before = server.Searches;

        var names = await FindNames(ldap, Ldap.WholeDomain);

        Assert.Equal(Computers, names.Distinct().Count());
        Assert.Equal(Computers, names.Count);
        Assert.Equal(3, server.Searches - before);
    }

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task Pages_stop_at_the_limit(bool isWindows)
    {
        using var ldap = await Connect(isWindows);
        var before = server.Searches;

        var names = await FindNames(ldap, 1500);

        Assert.Equal(1500, names.Count);
        Assert.Equal(2, server.Searches - before);
    }

    [Theory]
    [MemberData(nameof(Connections))]
    public async Task A_short_list_is_one_search(bool isWindows)
    {
        using var ldap = await Connect(isWindows);
        var before = server.Searches;

        Assert.Equal(Ldap.PageSize, (await FindNames(ldap, Ldap.PageSize)).Count);
        Assert.Equal(5, (await FindNames(ldap, 5)).Count);
        Assert.Equal(2, server.Searches - before);
    }

    private static async Task<List<string?>> FindNames(ILdap ldap, int limit)
    {
        var rows = await ldap.Find(BaseDn, "(objectCategory=computer)", true, ["cn"], limit, Stop);
        return [.. rows.Select(row => row.Text("cn"))];
    }

    private async Task<ILdap> Connect(bool isWindows)
    {
        if (!isWindows)
        {
            var managed = new LdapConnection();
            await managed.ConnectAsync("127.0.0.1", server.Port, Stop);
            return new Ldap.ManagedLdap(managed, BaseDn, false);
        }

        var windows = new Protocols.LdapConnection(new Protocols.LdapDirectoryIdentifier("127.0.0.1", server.Port))
        {
            AuthType = Protocols.AuthType.Anonymous,
        };
        windows.SessionOptions.ProtocolVersion = 3;
        windows.SessionOptions.ReferralChasing = Protocols.ReferralChasingOptions.None;
        return new Ldap.WindowsLdap(windows, BaseDn);
    }
}
