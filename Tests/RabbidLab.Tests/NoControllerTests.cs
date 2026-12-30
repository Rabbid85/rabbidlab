using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the sign-in page's warning when no domain controller answers</summary>
public sealed class NoControllerTests
{
    private static readonly ControllerSearch NoRoute = new("contoso.com", "SERVER1", Vpn: null, Found: 2, Unresolved: null);

    [Theory]
    [InlineData("dc01.contoso.com")]
    [InlineData(null)]
    public void A_vpn_is_named_first_even_when_names_dont_resolve(string? unresolved)
    {
        var warning = NoController.For(NoRoute with { Vpn = "Contoso VPN", Unresolved = unresolved });

        Assert.Equal("VPN detected.", warning.Title);
        Assert.Contains("(SERVER1) is connected to a VPN (Contoso VPN) and can't reach a domain controller for contoso.com.", warning.Text);
        Assert.Contains("Disconnect from the VPN, or use a local account.", warning.Text);
        Assert.DoesNotContain("DNS", warning.Text);
    }

    [Fact]
    public void Without_a_vpn_it_tells_dns_from_no_route()
    {
        var unresolved = NoController.For(NoRoute with { Unresolved = "dc01.contoso.com" });
        var none = NoController.For(NoRoute with { Found = 0 });
        var route = NoController.For(NoRoute);

        Assert.Contains("can't look up dc01.contoso.com in DNS", unresolved.Text);
        Assert.Contains("finds no domain controllers for contoso.com in DNS", none.Text);
        Assert.Equal("Domain controllers not reachable.", route.Title);
        Assert.Contains("(SERVER1)", route.Text);
    }
}
