using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what makes a scan valid, and how it reads</summary>
public sealed class ScanStepsTests
{
    private static ScanTarget Target(string cidr, string? site = null) => new() { Cidr = cidr, Name = cidr, Site = site };

    [Fact]
    public void A_label_says_what_is_scanned()
    {
        var server = Target("192.168.2.0/24", "This server");
        var atlanta = Target("10.10.1.0/24", "HQ-ATL");
        var typed = Target("10.99.0.0/24");

        Assert.Equal("the network", ScanSteps.Label([]));
        Assert.Equal("10.99.0.0/24", ScanSteps.Label([typed]));
        Assert.Equal("This server", ScanSteps.Label([server]));
        Assert.Equal("This server and HQ-ATL", ScanSteps.Label([server, atlanta]));
        Assert.Equal("This server, HQ-ATL and added ranges", ScanSteps.Label([server, atlanta, typed]));
        Assert.Equal(
            "HQ-ATL, BR-CHI and 2 more sites",
            ScanSteps.Label([atlanta, Target("2.0.0.0/24", "BR-CHI"), Target("3.0.0.0/24", "BR-BOS"), Target("4.0.0.0/24", "DC-ASH")]));
    }

    [Fact]
    public void A_problem_says_what_to_change()
    {
        var good = Target("10.10.1.9/24", "HQ-ATL");
        var tooManyRanges = Enumerable.Range(0, 129).Select(i => Target($"10.10.{i}.0/24"));
        var tooManyAddresses = Enumerable.Range(0, 17).Select(i => Target($"10.{i}.0.0/20"));

        Assert.Null(ScanSteps.Problem(new ScanStep { Targets = [good] }));
        Assert.Equal("Choose the ranges each Scan the network step scans.", ScanSteps.Problem(null));
        Assert.Equal("Choose the ranges each Scan the network step scans.", ScanSteps.Problem(new ScanStep()));
        Assert.StartsWith("A scan can take up to 128 ranges", ScanSteps.Problem(new ScanStep { Targets = [.. tooManyRanges] }));
        Assert.StartsWith("10.0.0.0/8 is not a range", ScanSteps.Problem(new ScanStep { Targets = [good, Target("10.0.0.0/8")] }));
        Assert.StartsWith("A scan can ping up to 65,536 addresses", ScanSteps.Problem(new ScanStep { Targets = [.. tooManyAddresses] }));
        Assert.StartsWith("Ping settings", ScanSteps.Problem(new ScanStep { Targets = [good], Pings = 9 }));
    }

    [Fact]
    public void A_range_is_kept_once_and_written_the_usual_way()
    {
        var kept = ScanSteps.Kept(new ScanStep
        {
            Targets = [new() { Cidr = "10.10.1.9/24", Name = " " }, Target("10.10.1.0/24")],
            Gap = 50,
        });

        var range = Assert.Single(kept.Targets);
        Assert.Equal("10.10.1.0/24", range.Cidr);
        Assert.Equal("10.10.1.0/24", range.Name);
        Assert.Equal(50, kept.Gap);
    }
}
