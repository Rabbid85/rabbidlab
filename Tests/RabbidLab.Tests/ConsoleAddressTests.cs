using System.Net;
using System.Text.Json;

namespace RabbidLab.Tests;

/// <summary>Settings, Console address: where the console opens, and its certificate.</summary>
public sealed class ConsoleAddressTests : AppTests
{
    [Fact]
    public async Task ListsTheComputerNameAndNeedsASignIn()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await App.Page().GetAsync("/api/console").Status());

        var page = await App.SignedIn();
        var answer = await page.GetJson("/api/console");
        var addresses = answer.Items("addresses");
        Assert.Contains(addresses, a => a.Text("what") == "Computer name"
            && a.Text("url").Contains(Environment.MachineName.ToLowerInvariant(), StringComparison.Ordinal));
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("certificate").ValueKind); // the test server has no HTTPS
    }

    [Fact]
    public async Task NoCertificateToDownloadOverHttp()
    {
        var page = await App.SignedIn();
        Assert.Equal(HttpStatusCode.NotFound, await page.GetAsync("/api/console/certificate").Status());
    }
}
