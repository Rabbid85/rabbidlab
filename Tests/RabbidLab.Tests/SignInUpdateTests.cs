using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Updater;

namespace RabbidLab.Tests;

/// <summary>updates from the sign-in page, and what holds them back</summary>
public sealed class SignInUpdateTests : AppTests
{
    [Fact]
    public async Task The_sign_in_page_sees_where_updating_stands_and_nothing_more()
    {
        var page = App.Page();

        var watch = await page.GetAsync("/api/update/watch?opened=true");
        using var said = JsonDocument.Parse(await watch.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, watch.StatusCode);
        Assert.True(said.RootElement.TryGetProperty("status", out _));
        Assert.False(said.RootElement.TryGetProperty("message", out _)); // why an update failed stays behind sign-in
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/update").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await page.PostAsync("/api/update/check", null).Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await page.PostAsync("/api/update/install", null).Status());
    }

    [Fact]
    public async Task The_sign_in_page_starts_an_update_only_when_one_is_waiting_to_install_by_itself()
    {
        var page = App.Page();

        var watch = await page.GetJson("/api/update/watch");
        var nothingWaiting = await page.PostAsync("/api/update/watch/install", null);
        var elsewhere = await App.CreateClient().PostAsync("/api/update/watch/install", null);

        Assert.False(watch.Is("installHere"));
        Assert.Equal(HttpStatusCode.Forbidden, nothingWaiting.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
    }

    [Fact]
    public async Task Only_a_signed_in_person_doing_something_holds_an_update_back()
    {
        var engine = App.Services.GetRequiredService<UpdateEngine>();
        var anyone = App.Page();

        // an uptime monitor, nobody signed in
        await anyone.GetAsync("/api/health");
        await anyone.GetAsync("/api/signin");
        await anyone.GetAsync("/api/status");
        Assert.False(engine.InUseNow);

        // what an open page asks by itself
        var admin = await App.SignedIn(confirmed: false);
        foreach (var poll in new[]
        {
            "/api/update",
            "/api/clients",
            "/api/sessions",
            "/api/links/states",
            "/api/clients/here",
            "/api/health",
            "/api/update/watch",
        })
        {
            Assert.Equal(HttpStatusCode.OK, await admin.GetAsync(poll).Status());
        }

        Assert.False(engine.InUseNow);

        await admin.GetAsync("/api/status");
        Assert.True(engine.InUseNow);
    }

    [Fact]
    public async Task The_sign_in_page_cannot_start_an_update_while_someone_is_working()
    {
        using var key = RSA.Create(2048);
        App.Services.GetRequiredService<UpdateOptions>().ReleasePublicKey = key.ExportSubjectPublicKeyInfoPem();
        var engine = App.Services.GetRequiredService<UpdateEngine>();
        var admin = await App.SignedIn();
        await admin.GetAsync("/api/status"); // someone is working
        var signature = Convert.ToBase64String(
            key.SignData(Release.Message("99.0.0", "ab12", 42, Product.Name), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        App.Updates.Offer = new UpdateOffer("99.0.0", 42, "ab12", "https://source.test/99.0.0", signature);
        await Wait.Until(
            async () => (await engine.TryNow(CancellationToken.None)).Status == UpdateStatus.Available,
            "the engine's own first look to end");

        var watch = await App.Page().GetJson("/api/update/watch");
        var install = await App.Page().PostAsync("/api/update/watch/install", null);

        Assert.Equal(UpdateStatus.Available, engine.State.Status); // ready, and waiting for whoever is working
        Assert.Equal("99.0.0", watch.Text("available"));
        Assert.False(watch.Is("installHere"));
        Assert.Equal(HttpStatusCode.Forbidden, install.StatusCode);
        Assert.Equal(UpdateStatus.Available, engine.State.Status);
    }
}
