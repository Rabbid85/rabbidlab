using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the name, icon and description a link gets from its site</summary>
public sealed class LinkLookupTests : AppTests
{
    [Fact]
    public async Task Looking_a_site_up_reads_its_name_icon_and_address()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        using var site = new FakeSite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><title>  My   NAS &amp; more </title><meta name=\"description\" content=\"Shares\">"
                                + "<link rel=\"icon\" href=\"/i.png\"></head></html>")),
                ["/i.png"] = ("application/octet-stream", png),
            });

        // a real lookup won't read this computer, so it's unguarded here
        var look = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var nothing = await SiteReader.Look("http://127.0.0.1:1", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("My NAS & more", look.Name);
        Assert.Equal("Shares", look.Description);
        Assert.Equal("127.0.0.1", look.Address);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), look.Icon);
        Assert.Null(look.Problem);
        Assert.NotNull(nothing.Problem);
        Assert.Equal("127.0.0.1", nothing.Address);
    }

    [Fact]
    public async Task An_icon_the_page_does_not_list_is_found_where_an_iDRAC_keeps_it()
    {
        // like an iDRAC 8, its front page moves on by script and its listed icon is empty
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9];
        using var site = new FakeSite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><link rel=\"shortcut icon\" href=\"data:image/x-icon;,\">"
                                + "<script>top.document.location.href = \"/login.html\";</script></head></html>")),
                ["/images/favicon.png"] = ("image/png", png),
            });

        var look = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), look.Icon);
    }

    [Fact]
    public async Task TrueNAS_gets_the_white_tab_icon_its_script_sets_and_the_listed_one_where_that_is_missing()
    {
        // TrueNAS lists a black phone icon and sets the real one by script
        byte[] black = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 1, 1, 1];
        byte[] white = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 2, 2, 2, 2];
        var page = Encoding.UTF8
            .GetBytes(
                "<html><head><title id=\"main-page-title\"></title>"
                    + "<link rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"assets/favicons/apple-touch-icon.png\"></head><body>"
                    + "<ix-root></ix-root></body></html>");
        using var site = new FakeSite(new()
        {
            ["/"] = ("text/html", page),
            ["/assets/favicons/apple-touch-icon.png"] = ("image/png", black),
            ["/assets/images/truenas_ondark_favicon.png"] = ("image/png", white),
        });
        using var older = new FakeSite(new()
        {
            ["/"] = ("text/html", page),
            ["/assets/favicons/apple-touch-icon.png"] = ("image/png", black),
        });

        var look = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var without = await SiteReader.Look($"http://127.0.0.1:{older.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(white), look.Icon);
        Assert.Equal("/assets/images/truenas_ondark_favicon.png", look.IconFrom);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(black), without.Icon);
    }

    [Fact]
    public async Task A_page_saying_unified_is_not_UniFi_and_a_big_ico_is_cut_down_to_one_picture()
    {
        // like Pelican's .ico, the 256 pixel picture is too big and the 64 pixel PNG is kept
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 7, 7, 7, 7];
        var big = new byte[300 * 1024];
        var ico = new byte[6 + 32 + big.Length + png.Length];
        ico[2] = 1;
        ico[4] = 2;
        void Entry(int at, byte side, int size, int offset)
        {
            ico[at] = side;
            ico[at + 1] = side;
            BitConverter.GetBytes((ushort) 1).CopyTo(ico, at + 4);
            BitConverter.GetBytes((ushort) 32).CopyTo(ico, at + 6);
            BitConverter.GetBytes((uint) size).CopyTo(ico, at + 8);
            BitConverter.GetBytes((uint) offset).CopyTo(ico, at + 12);
        }

        Entry(6, 0, big.Length, 38);
        Entry(22, 64, png.Length, 38 + big.Length);
        png.CopyTo(ico, 38 + big.Length);
        using var site = new FakeSite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><title>Phones</title><meta name=\"description\" content=\"Calls and chat\">"
                                + "<link rel=\"icon\" href=\"/big.ico\"></head><body>Unified communications</body></html>")),
                ["/big.ico"] = ("image/x-icon", ico),
            });

        var look = await SiteReader.Look(
            $"http://127.0.0.1:{site.Port}",
            new LookOptions(Guarded: false, Describe: true),
            CancellationToken.None);

        Assert.Equal("Calls and chat", look.Description);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), look.Icon);
        Assert.Null(KnownSites.Describe("Hulu", "https://www.hulu.com/")); // and an internet site isn't described from its page at all
    }

    [Fact]
    public async Task An_icon_saved_before_origins_were_kept_gives_way_to_the_tab_icon_when_the_site_serves_it()
    {
        // like Plex, its phone icon is another design than the tab's
        byte[] tab = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 1, 1, 1];
        byte[] phone = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 2, 2, 2, 2];
        var page = Encoding.UTF8
            .GetBytes(
                "<html><head><title>Plex</title><link rel=\"shortcut icon\" href=\"/tab.png\">"
                    + "<link rel=\"apple-touch-icon-precomposed\" sizes=\"144x144\" href=\"/phone.png\"></head></html>");
        Dictionary<string, (string Type, byte[] Body)> pages = new()
        {
            ["/"] = ("text/html", page),
            ["/b/"] = ("text/html", page),
            ["/tab.png"] = ("image/png", tab),
            ["/phone.png"] = ("image/png", phone),
        };
        using var site = new FakeSite(pages);
        static string Png(byte[] bytes) => "data:image/png;base64," + Convert.ToBase64String(bytes);
        var admin = await App.SignedIn();
        async Task<string> Add(object link) => await admin.PostAsJsonAsync("/api/links", link).Id();
        var old = await Add(new { url = $"http://127.0.0.1:{site.Port}/", name = "Plex", description = "Media", icon = Png(phone) });
        var mine = await Add(new
        {
            url = $"http://127.0.0.1:{site.Port}/b/",
            name = "Mine",
            description = "Media",
            icon = Png([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9]),
        });
        var quiet = await Add(new { url = "http://127.0.0.1:1/", name = "Quiet", description = "Media", icon = Png(phone) });

        // saved by a version that didn't keep where icons came from
        var links = App.Services.GetRequiredService<Links>();
        foreach (var l in links.All())
        {
            l.IconFrom = null;
        }

        Assert.All(links.All(), l => Assert.Null(l.IconFrom));

        var swapped = await links.Refresh(old, CancellationToken.None, guarded: false);
        var kept = await links.Refresh(mine, CancellationToken.None, guarded: false);
        await links.Refresh(quiet, CancellationToken.None, guarded: false);
        var all = links.All().ToDictionary(l => l.Id);

        Assert.Equal(["icon"], swapped!.Changed);
        Assert.Equal(Png(tab), all[old].Icon);
        Assert.Equal("/tab.png", all[old].IconFrom);
        Assert.Empty(kept!.Changed);
        Assert.Equal("own", all[mine].IconFrom); // their own, never swapped
        Assert.Equal("kept", all[quiet].IconFrom); // no answer, so it's left alone

        // a new icon on the site only replaces one that came from the site
        byte[] fresh = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 3, 3, 3, 3];
        pages["/tab.png"] = ("image/png", fresh);
        var followed = await links.Refresh(old, CancellationToken.None, guarded: false);
        await links.Refresh(mine, CancellationToken.None, guarded: false);
        all = links.All().ToDictionary(l => l.Id);
        Assert.Equal(["icon"], followed!.Changed);
        Assert.Equal(Png(fresh), all[old].Icon);
        Assert.Equal("own", all[mine].IconFrom);
        Assert.Equal(Png(phone), all[quiet].Icon);
    }

    [Fact]
    public async Task Refresh_fills_in_what_a_link_is_missing_and_keeps_what_was_set_by_hand()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 5, 6, 7, 8];
        var page = Encoding.UTF8
            .GetBytes(
                "<html><head><title>Shelfy</title><meta name=\"description\" content=\"Pantry list\"><link rel=\"icon\" href=\"/i.png\">"
                    + "</head></html>");
        using var site = new FakeSite(new()
        {
            ["/"] = ("text/html", page),
            ["/b/"] = ("text/html", page),
            ["/i.png"] = ("application/octet-stream", png),
        });
        var admin = await App.SignedIn();
        async Task<string> Add(object link) => await admin.PostAsJsonAsync("/api/links", link).Id();
        var bare = await Add(new { url = $"http://127.0.0.1:{site.Port}/", name = "Pantry" });
        var mine = await Add(new
        {
            url = $"http://127.0.0.1:{site.Port}/b/",
            name = "My pantry",
            description = "My own words",
            icon = "none",
            address = "pantry.lan",
        });
        var quiet = await Add(new { url = "http://127.0.0.1:1", name = "Quiet" });
        var links = App.Services.GetRequiredService<Links>();

        // a real lookup won't read this computer, so it's unguarded here
        var filled = await links.Refresh(bare, CancellationToken.None, guarded: false);
        var kept = await links.Refresh(mine, CancellationToken.None, guarded: false);
        var none = await links.Refresh(quiet, CancellationToken.None, guarded: false);
        var again = await links.Refresh(bare, CancellationToken.None, guarded: false);
        var missing = await admin.PostAsync("/api/links/nope/refresh", null);
        var all = links.All().ToDictionary(l => l.Id);

        Assert.Equal(["icon", "description"], filled!.Changed);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), all[bare].Icon);
        Assert.Equal("Pantry list", all[bare].Description);
        Assert.Equal("Pantry", all[bare].Name);
        Assert.Empty(kept!.Changed);
        Assert.Equal("none", all[mine].Icon);
        Assert.Equal("My own words", all[mine].Description);
        Assert.Equal("pantry.lan", all[mine].Address);
        Assert.Empty(none!.Changed);
        Assert.NotNull(none.Problem);
        Assert.Empty(again!.Changed); // nothing left to fill in
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task A_lookup_follows_a_front_page_to_the_real_one_and_leaves_a_broken_icon()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

        // ESXi's front page only moves on to /ui
        using var sends = new FakeSite(new()
        {
            ["/"] = (
                "text/html",
                Encoding.UTF8.GetBytes("<html><head><meta http-equiv=\"refresh\" content=\"0;URL='/ui'\"/></head></html>")),
            ["/ui"] = (
                "text/html",
                Encoding.UTF8.GetBytes("<html><head><title>Host client</title><link rel=\"icon\" href=\"/ui/i.png\"></head></html>")),
            ["/ui/i.png"] = ("image/png", png),
        });

        // vCenter's front page has no icon and a scripted title, the page behind its first link has both
        using var launcher = new FakeSite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><script>document.write(\"<title>\" + ID_VC_Welcome + \"</title>\");</script></head><body>"
                                + "<a href=\"#top\">Top</a><a href=\"/ui/\">Launch</a></body></html>")),
                ["/ui/"] = (
                    "text/html",
                    Encoding.UTF8.GetBytes("<html><head><title>vSphere Client</title><link rel=\"icon\" href=\"i.png\"></head></html>")),
                ["/ui/i.png"] = ("image/png", png),
            });

        // an icon file that stops after its header
        using var broken = new FakeSite(new()
        {
            ["/"] = (
                "text/html",
                Encoding.UTF8.GetBytes("<html><head><title>iDRAC</title><link rel=\"icon\" href=\"/i.ico\"></head></html>")),
            ["/i.ico"] = ("image/x-icon", [0, 0, 1, 0, 1, 0, 16, 16]),
        });

        var sent = await SiteReader.Look($"http://127.0.0.1:{sends.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var launched = await SiteReader.Look($"http://127.0.0.1:{launcher.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var plain = await SiteReader.Look($"http://127.0.0.1:{broken.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("Host client", sent.Name);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), sent.Icon);
        Assert.Equal("vSphere Client", launched.Name);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), launched.Icon);
        Assert.Equal("iDRAC", plain.Name);
        Assert.Null(plain.Icon);
    }

    [Fact]
    public async Task A_site_that_sends_readers_to_a_sign_in_page_somewhere_else_keeps_its_own_icon_and_doesn_t_take_that_page_s_name()
    {
        byte[] own = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        byte[] theirs = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9];

        // the sign-in service somewhere else, with a logo of its own
        using var signIn = new FakeSite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8.GetBytes(
                        "<html><head><title>Something went wrong</title><link rel=\"icon\" href=\"/logo.png\"></head></html>")),
                ["/logo.png"] = ("image/png", theirs),
            },
            at: "127.0.0.2");

        // sends anyone not signed in over there, but still serves its own icon
        using var helpdesk = new FakeSite(new()
        {
            ["/"] = (
                "text/html",
                Encoding.UTF8.GetBytes(
                    $"<html><head><meta http-equiv=\"refresh\" content=\"0;url=http://127.0.0.2:{signIn.Port}/\"></head></html>")),
            ["/favicon.ico"] = ("image/png", own),
        });

        var look = await SiteReader.Look($"http://127.0.0.1:{helpdesk.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Null(look.Name);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(own), look.Icon);
    }

    [Theory]
    [InlineData("helpdesk.contoso.com", "helpdesk.contoso.com", true)]
    [InlineData("helpdesk.contoso.com", "login.microsoftonline.com", false)]
    [InlineData("example.com", "www.example.com", true)]
    [InlineData("nas", "nas.contoso.com", true)]
    [InlineData("nas", "plex.contoso.com", false)]
    [InlineData("shop.example.co.uk", "login.example.co.uk", true)]
    [InlineData("shop.example.co.uk", "login.other.co.uk", false)]
    [InlineData("192.0.2.23", "192.0.2.24", false)]
    [InlineData("192.0.2.23", "truenas.contoso.com", false)]
    public void A_page_that_ends_up_under_another_name_is_the_same_site_only_under_the_same_domain(string from, string to, bool same) =>
        Assert.Equal(same, SiteAddress.IsSameSite(from, to));

    [Fact]
    public void Known_products_are_recognised_by_name_host_name_or_page()
    {
        Assert.Equal("TrueNAS storage", KnownSites.Describe("nas01", "https://truenas.contoso.com"));
        Assert.Equal("Dell iDRAC out-of-band management", KnownSites.Describe("idrac-r730", "https://192.0.2.7"));
        Assert.Equal("UniFi network console", KnownSites.Describe("UniFi OS", "https://192.0.2.1"));

        // the real ones have titles a script fills in
        Assert.Equal(
            "VMware ESXi host",
            KnownSites.Describe(
                "r640",
                "https://192.0.2.21/ui/",
                "<html ng-app=\"esxUiApp\"><meta name=\"description\" content=\"ESXi Host Client\">"));
        Assert.Equal(
            "TrueNAS storage",
            KnownSites.Describe(null, "https://192.0.2.23", "<title id=\"main-page-title\"></title><body><ix-root></ix-root></body>"));
        Assert.Equal(
            "VMware vCenter Server",
            KnownSites.Describe(
                null,
                "https://192.0.2.19",
                "<meta name=\"description\" content=\"VMware vSphere is ... VMware ESX Server ...\">"));
        Assert.Null(KnownSites.Describe("Complex", "https://example.lan", "<p>Nothing to see</p>"));
        Assert.True(KnownSites.IsOurs("TrueNAS storage"));
        Assert.False(KnownSites.IsOurs("ZFS storage, SMB shares"));
    }

    [Fact]
    public async Task A_lookup_describes_a_known_product_only_when_asked_to()
    {
        using var site = new FakeSite(new()
        {
            ["/"] = (
                "text/html",
                "<html><head><title>Pi-hole - dns01</title><meta name=\"description\" content=\"Network-wide ad blocking\"></head></html>"u8
                    .ToArray()),
        });

        var plain = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var described = await SiteReader.Look(
            $"http://127.0.0.1:{site.Port}",
            new LookOptions(Guarded: false, Describe: true),
            CancellationToken.None);

        Assert.Equal("Network-wide ad blocking", plain.Description);
        Assert.Equal("Pi-hole DNS filtering", described.Description);
    }

    [Fact]
    public async Task Turning_descriptions_off_removes_the_written_ones_and_on_puts_them_back()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://truenas.lab", name = "truenas" });
        await admin.PostAsJsonAsync("/api/links", new
        {
            url = "https://idrac.lab",
            name = "iDRAC R730",
            description = "Dell iDRAC out-of-band management",
        });
        await admin.PostAsJsonAsync("/api/links", new { url = "http://127.0.0.1:1", name = "Grafana", description = "Mine" });
        static string? About(JsonElement now, string name) =>
            now.Items("links").First(l => l.Text("name") == name).Text("description");

        var off = await admin.PostAsJsonAsync("/api/links/checks", new { describe = false }).Json();
        var on = await admin.PostAsJsonAsync("/api/links/checks", new { describe = true }).Json();

        Assert.False(off.GetProperty("checks").Is("describe"));
        Assert.Null(About(off, "iDRAC R730"));
        Assert.Equal("Mine", About(off, "Grafana"));
        Assert.True(on.GetProperty("checks").Is("describe"));
        Assert.Equal("TrueNAS storage", About(on, "truenas"));
        Assert.Equal("Dell iDRAC out-of-band management", About(on, "iDRAC R730"));
        Assert.Equal("Mine", About(on, "Grafana")); // typed by hand, so it stays
    }

    [Fact]
    public async Task A_lookup_never_reads_a_site_on_this_server_or_a_link_local_address()
    {
        using var site = new FakeSite(new()
        {
            ["/"] = ("text/html", "<html><head><title>Something private</title></head></html>"u8.ToArray()),
        });

        var here = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(), CancellationToken.None);
        var byName = await SiteReader.Look($"http://localhost:{site.Port}", new LookOptions(), CancellationToken.None);

        Assert.Contains("on this server", here.Problem);
        Assert.Equal("127.0.0.1", here.Name); // the host as typed, nothing the site says
        Assert.Contains("on this server", byName.Problem);
        Assert.Equal("localhost", byName.Name);

        // this computer, link-local (cloud metadata lives there) and "any address"
        Assert.All(
            new[] { "127.0.0.1", "127.8.9.10", "::1", "::ffff:127.0.0.1", "169.254.169.254", "fe80::1", "0.0.0.0", "::" },
            a => Assert.True(SiteAddress.IsRefused(IPAddress.Parse(a)), a));

        // the rest of the LAN is what Links is for
        Assert.All(
            new[] { "192.0.2.10", "198.51.100.7", "fd12:3456::1", "8.8.8.8" },
            a => Assert.False(SiteAddress.IsRefused(IPAddress.Parse(a)), a));
    }

    [Fact]
    public async Task A_refresh_says_so_the_first_time_a_site_does_not_answer()
    {
        var links = App.Services.GetRequiredService<Links>();
        var icon = "data:image/png;base64,AAAA";
        var (link, _) = links.Save(null, new LinkForm("Quiet", "http://127.0.0.1:1", null, null, null, icon), new LinkSaver("test"));
        links.All().Single().IconFrom = null; // saved by an old version

        var first = await links.Refresh(link!.Id, CancellationToken.None, guarded: false);

        Assert.Empty(first!.Changed);
        Assert.Contains("did not respond", first.Problem);
        Assert.Equal(icon, first.Link.Icon);
    }
}
