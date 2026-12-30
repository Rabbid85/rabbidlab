using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PortalIconsTests : AppTests
{
    private static string Png(string what) => "data:image/png;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(what));

    private void Site(string host, string? icon)
    {
        App.Portals.Catalogue.Add(new PortalSite(host, $"https://{host}/"));
        App.Portals.Gives[$"https://{host}/"] = icon;
    }

    private async Task<JsonElement> Listed(HttpClient page)
    {
        var first = await page.GetJson("/api/links/portals/icons");
        await App.Services.GetRequiredService<PortalIcons>().Pulling;
        return first.Is("pulling") ? await page.GetJson("/api/links/portals/icons") : first;
    }

    [Fact]
    public async Task Each_site_is_asked_once_and_only_an_icon_of_its_own_is_served()
    {
        // one picture for four sites tells none of them apart, like Microsoft's
        foreach (var host in new[] { "a.example", "b.example", "c.example", "d.example" })
        {
            Site(host, Png("the same mark"));
        }

        Site("own.example", Png("its own"));
        Site("pair-1.example", Png("one product, two sites"));
        Site("pair-2.example", Png("one product, two sites"));
        Site("none.example", null);
        Site("page.example", "data:text/html;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("<script>alert(1)</script>")));
        var admin = await App.SignedIn();

        var listed = await Listed(admin);
        var again = await Listed(admin);
        var picture = await admin.GetAsync("/api/links/portals/icons/own.example");
        var shared = await admin.GetAsync("/api/links/portals/icons/a.example");
        var page = await admin.GetAsync("/api/links/portals/icons/page.example");
        var stranger = await App.Page().GetAsync("/api/links/portals/icons");

        var own = listed.GetProperty("icons").EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(new[] { "own.example", "pair-1.example", "pair-2.example" }, own);
        Assert.False(again.Is("pulling"));
        Assert.Equal(9, App.Portals.Asked); // the second look asked no site again
        Assert.Equal(HttpStatusCode.OK, picture.StatusCode);
        Assert.Equal("image/png", picture.Content.Headers.ContentType?.MediaType);
        Assert.Equal("its own", await picture.Content.ReadAsStringAsync());
        Assert.Contains("immutable", picture.Headers.CacheControl?.ToString());
        Assert.Contains("sandbox", string.Join(' ', picture.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal(HttpStatusCode.NotFound, shared.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode); // never anything but a picture
        Assert.NotEqual(HttpStatusCode.OK, stranger.StatusCode); // signed in only
    }

    [Fact]
    public async Task Icons_are_pulled_again_after_thirty_days_and_a_site_that_stops_answering_keeps_its_icon()
    {
        Site("own.example", Png("its own"));
        Site("other.example", Png("another"));
        var admin = await App.SignedIn();
        await Listed(admin);

        App.Clock.Advance(TimeSpan.FromDays(29));
        admin = await App.SignedIn(); // the sign-in has run out by then
        await Listed(admin);
        var before = App.Portals.Asked;
        App.Portals.Gives["https://own.example/"] = null; // it is down on the day they are pulled again
        App.Portals.Gives["https://other.example/"] = Png("a new one");
        App.Clock.Advance(TimeSpan.FromDays(2));
        admin = await App.SignedIn(); // the sign-in has run out by then
        var later = await Listed(admin);
        var kept = await admin.GetAsync("/api/links/portals/icons/own.example");
        var changed = await admin.GetAsync("/api/links/portals/icons/other.example");

        Assert.Equal(2, before);
        Assert.Equal(4, App.Portals.Asked);
        Assert.Equal(2, later.GetProperty("icons").EnumerateObject().Count());
        Assert.Equal("its own", await kept.Content.ReadAsStringAsync());
        Assert.Equal("a new one", await changed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task With_nothing_from_any_site_they_are_asked_again_the_next_day_and_a_new_site_is_asked_alone()
    {
        Site("own.example", null); // the server has no way out to the internet
        var admin = await App.SignedIn();

        var none = await Listed(admin);
        await Listed(admin);
        var sameDay = App.Portals.Asked;
        App.Portals.Gives["https://own.example/"] = Png("its own");
        App.Clock.Advance(TimeSpan.FromHours(25));
        admin = await App.SignedIn(); // the sign-in has run out by then
        var next = await Listed(admin);
        Site("new.example", Png("a new portal"));
        var grown = await Listed(admin);

        Assert.Empty(none.GetProperty("icons").EnumerateObject());
        Assert.Equal(1, sameDay);
        Assert.Single(next.GetProperty("icons").EnumerateObject());
        Assert.Equal(2, grown.GetProperty("icons").EnumerateObject().Count());
        Assert.Equal(3, App.Portals.Asked); // own.example twice, new.example once
    }

    [Fact]
    public void The_sites_are_the_catalogue_pages_own_list()
    {
        var some = PortalSites.From("""
            G('m365', 'Microsoft 365', [
             ['Admin', 'https://admin.microsoft.com', 'Manage.'],
             ['Users', 'https://admin.microsoft.com/#/users', 'Add.'],
             ['Tool', 'https://Tools.Example:8443/x', "It's one"],
            ]);
            """);
        var env = App.Services.GetRequiredService<IWebHostEnvironment>();
        using var reader = new StreamReader(env.WebRootFileProvider.GetFileInfo("Assets/portal-catalog.js").CreateReadStream());
        var real = PortalSites.From(reader.ReadToEnd());

        Assert.Equal(
            new[]
            {
                new PortalSite("admin.microsoft.com", "https://admin.microsoft.com"),
                new PortalSite("tools.example:8443", "https://Tools.Example:8443/x"),
            },
            some);
        Assert.True(real.Count > 50, $"{real.Count} sites");
        Assert.Contains(real, s => s.Host == "admin.microsoft.com");
        Assert.Equal(real.Count, real.Select(s => s.Host).Distinct().Count());
    }
}
