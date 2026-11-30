using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Admin portals' own icons: pulled from each site once, kept, and served only when a site's own.</summary>
public sealed class PortalIconsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-portal-icons-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public PortalIconsTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    private static string Png(string what) => "data:image/png;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(what));

    private void Site(string host, string? icon)
    {
        app.Portals.Catalogue.Add(new PortalSite(host, $"https://{host}/"));
        app.Portals.Gives[$"https://{host}/"] = icon;
    }

    private async Task<JsonElement> Listed(HttpClient page)
    {
        var first = await page.GetFromJsonAsync<JsonElement>("/api/links/portals/icons");
        await app.Services.GetRequiredService<PortalIcons>().Pulling;
        return first.GetProperty("pulling").GetBoolean() ? await page.GetFromJsonAsync<JsonElement>("/api/links/portals/icons") : first;
    }

    [Fact]
    public async Task Each_site_is_asked_once_and_only_an_icon_of_its_own_is_served()
    {
        // Four sites give the same picture, as twenty Microsoft sites do: it tells none of them apart.
        foreach (var host in new[] { "a.example", "b.example", "c.example", "d.example" })
        {
            Site(host, Png("the same mark"));
        }
        Site("own.example", Png("its own"));
        Site("pair-1.example", Png("one product, two sites"));
        Site("pair-2.example", Png("one product, two sites"));
        Site("none.example", null);
        Site("page.example", "data:text/html;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("<script>alert(1)</script>")));
        var admin = await app.SignedIn();

        var listed = await Listed(admin);
        var again = await Listed(admin);
        var picture = await admin.GetAsync("/api/links/portals/icons/own.example");
        var shared = await admin.GetAsync("/api/links/portals/icons/a.example");
        var page = await admin.GetAsync("/api/links/portals/icons/page.example");
        var stranger = await app.Page().GetAsync("/api/links/portals/icons");

        var own = listed.GetProperty("icons").EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(new[] { "own.example", "pair-1.example", "pair-2.example" }, own);
        Assert.False(again.GetProperty("pulling").GetBoolean());
        Assert.Equal(9, app.Portals.Asked); // the second look asked no site again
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
        var admin = await app.SignedIn();
        await Listed(admin);

        app.Clock.Advance(TimeSpan.FromDays(29));
        admin = await app.SignedIn(); // the sign-in has run out by then
        await Listed(admin);
        var before = app.Portals.Asked;
        app.Portals.Gives["https://own.example/"] = null; // it is down on the day they are pulled again
        app.Portals.Gives["https://other.example/"] = Png("a new one");
        app.Clock.Advance(TimeSpan.FromDays(2));
        admin = await app.SignedIn(); // the sign-in has run out by then
        var later = await Listed(admin);
        var kept = await admin.GetAsync("/api/links/portals/icons/own.example");
        var changed = await admin.GetAsync("/api/links/portals/icons/other.example");

        Assert.Equal(2, before);
        Assert.Equal(4, app.Portals.Asked);
        Assert.Equal(2, later.GetProperty("icons").EnumerateObject().Count());
        Assert.Equal("its own", await kept.Content.ReadAsStringAsync());
        Assert.Equal("a new one", await changed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task With_nothing_from_any_site_they_are_asked_again_the_next_day_and_a_new_site_is_asked_alone()
    {
        Site("own.example", null); // the server has no way out to the internet
        var admin = await app.SignedIn();

        var none = await Listed(admin);
        await Listed(admin);
        var sameDay = app.Portals.Asked;
        app.Portals.Gives["https://own.example/"] = Png("its own");
        app.Clock.Advance(TimeSpan.FromHours(25));
        admin = await app.SignedIn(); // the sign-in has run out by then
        var next = await Listed(admin);
        Site("new.example", Png("a new portal"));
        var grown = await Listed(admin);

        Assert.Empty(none.GetProperty("icons").EnumerateObject());
        Assert.Equal(1, sameDay);
        Assert.Single(next.GetProperty("icons").EnumerateObject());
        Assert.Equal(2, grown.GetProperty("icons").EnumerateObject().Count());
        Assert.Equal(3, app.Portals.Asked); // own.example twice, new.example once
    }

    [Fact]
    public void The_sites_are_the_catalogue_pages_own_list()
    {
        var some = PortalSites.From("G('m365', 'Microsoft 365', [\n ['Admin', 'https://admin.microsoft.com', 'Manage.'],\n ['Users', 'https://admin.microsoft.com/#/users', 'Add.'],\n ['Tool', 'https://Tools.Example:8443/x', \"It's one\"],\n]);");
        var env = app.Services.GetRequiredService<IWebHostEnvironment>();
        using var reader = new StreamReader(env.WebRootFileProvider.GetFileInfo("Assets/portal-catalog.js").CreateReadStream());
        var real = PortalSites.From(reader.ReadToEnd());

        Assert.Equal(new[] { new PortalSite("admin.microsoft.com", "https://admin.microsoft.com"), new PortalSite("tools.example:8443", "https://Tools.Example:8443/x") }, some);
        Assert.True(real.Count > 50, $"{real.Count} sites");
        Assert.Contains(real, s => s.Host == "admin.microsoft.com");
        Assert.Equal(real.Count, real.Select(s => s.Host).Distinct().Count());
    }
}
