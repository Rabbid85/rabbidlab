using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class DomainSettingsTests : IDisposable
{
    private const string Domain = "DC=amw,DC=com";

    private readonly string data = Directory.CreateTempSubdirectory("rabbidlab-tests-").FullName;
    private readonly FakeLdap ad = new();
    private readonly TestApp app;

    public DomainSettingsTests() => app = new TestApp(data) { Ldap = ad };

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, recursive: true);
    }

    private async Task<DirectoryTools> Connect()
    {
        var tools = app.Services.GetRequiredService<DirectoryTools>();
        var form = new SetupForm("amw.com", "svc-existing", "right", Existing: true, null, null, Domain);
        await tools.Connect(form, "admin", CancellationToken.None);
        return tools;
    }

    [Fact]
    public async Task One_check_nobody_may_read_leaves_the_rest_of_the_page_alone()
    {
        var tools = await Connect();
        var before = await tools.DomainSettings(CancellationToken.None);
        ad.Fail = what => what.Contains(":=8192", StringComparison.Ordinal)
            ? new LdapRefused(LdapRefused.InsufficientRights, "Insufficient access")
            : null;

        var after = await tools.DomainSettings(CancellationToken.None);

        // dcos comes out of the same check as dcs
        Assert.Equal(before.Select(setting => setting.Key).Where(key => key != "dcos"), after.Select(setting => setting.Key));
        Assert.Equal("Could not be read", after.Single(setting => setting.Key == "dcs").Now);
        Assert.Contains(after, setting => setting.Now != "Could not be read");
    }

    [Fact]
    public async Task Sites_come_with_their_IPv4_subnets_and_the_empty_ones_stay_out()
    {
        const string Sites = "CN=Sites,CN=Configuration," + Domain;
        void AddSite(string name) => ad.Add($"CN={name},{Sites}", ("objectClass", "site"), ("cn", name), ("location", $"{name} street"));
        void AddSubnet(string range, string site) =>
            ad.Add($"CN={range},CN=Subnets,{Sites}", ("objectClass", "subnet"), ("cn", range), ("siteObject", $"CN={site},{Sites}"));
        AddSite("Warehouse");
        AddSite("Office");
        AddSite("Closed");
        AddSubnet("10.0.1.0/24", "Office");
        AddSubnet("10.0.2.0/24", "Office");
        AddSubnet("fd00::/64", "Closed");
        AddSubnet("10.0.9.0/24", "Warehouse");
        var tools = await Connect();

        var sites = await tools.SiteSubnets(CancellationToken.None);

        Assert.Equal(["Office", "Warehouse"], sites.Select(site => site.Name));
        Assert.Equal("Office street", sites[0].About);
        Assert.Equal(["10.0.1.0/24", "10.0.2.0/24"], sites[0].Subnets.Select(subnet => subnet.Cidr));
    }
}
