using System.Net;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class RiskNoticeTests : AppTests
{
    private static async Task<bool> SignedIn(HttpClient page) =>
        (await page.GetJson("/api/signin")).GetProperty("user").ValueKind == JsonValueKind.Object;

    private async Task<(HttpClient Page, JsonElement Said)> PastTheCode(HttpClient admin, string account)
    {
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = account,
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();
        var page = App.RawPage();
        var first = await page.PostAsJsonAsync("/api/signin", new { username = account, password = "user password" }).Json();
        var secret = first.GetProperty("setup").Text("secret");
        App.MfaSecrets[account] = secret;
        var coded = await page.PostAsJsonAsync("/api/signin/mfa", new { ticket = first.Text("ticket"), code = App.MfaCode(account) });
        Assert.Equal(HttpStatusCode.OK, coded.StatusCode);

        return (page, await coded.Json());
    }

    [Fact]
    public void The_notice_is_read_from_notice_txt()
    {
        Assert.Equal("Use at your own risk", RiskNotice.Title);
        Assert.False(string.IsNullOrWhiteSpace(RiskNotice.Version));
        Assert.Equal(7, RiskNotice.Sections.Count);
        Assert.All(RiskNotice.Sections, s => Assert.True(s.Heading.Length > 0 && s.Text.Length > 40));
        Assert.Equal("No warranty", RiskNotice.Sections[1].Heading);
        Assert.Equal(16, RiskNotice.Wording.Length);

        var (title, version, sections) = RiskNotice.Parse("Title\r\nMay 2027\r\n\r\nFirst\r\nOne line\r\nwrapped.\r\n  \r\nSecond\nTwo.\n");
        Assert.Equal(("Title", "May 2027"), (title, version));
        Assert.Equal([new RiskNoticeSection("First", "One line wrapped."), new RiskNoticeSection("Second", "Two.")], sections);
    }

    [Fact]
    public async Task There_is_no_session_until_the_notice_is_accepted_and_it_is_asked_once()
    {
        var admin = await App.SignedIn();
        var (page, said) = await PastTheCode(admin, "mlopez");

        Assert.Equal("Use at your own risk", said.GetProperty("notice").Text("title"));
        Assert.Equal(7, said.GetProperty("notice").Items("sections").Count);
        Assert.False(said.TryGetProperty("user", out _));
        Assert.False(await SignedIn(page));
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());

        var accepted = await page.PostAsJsonAsync("/api/signin/notice", new { ticket = said.Text("ticket"), accept = true }).Json();
        Assert.Equal("mlopez", accepted.GetProperty("user").Text("username"));
        Assert.True(await SignedIn(page));

        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Accepted the Use at your own risk notice", log);

        // Next time: the password and the code, and straight in.
        var again = App.RawPage();
        var first = await again.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Json();
        var after = await again.PostAsJsonAsync("/api/signin/mfa", new
        {
            ticket = first.Text("ticket"),
            code = App.MfaCode("mlopez"),
        }).Json();
        Assert.False(after.TryGetProperty("notice", out _));
        Assert.True(await SignedIn(again));
    }

    [Fact]
    public async Task Accepted_on_the_sign_in_page_before_the_password_signs_straight_in()
    {
        var admin = await App.SignedIn();
        var shown = (await App.RawPage().GetJson("/api/signin")).GetProperty("notice");
        Assert.Equal(RiskNotice.Wording, shown.Text("wording"));

        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "owenp",
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();

        var page = App.RawPage();
        var first = await page.PostAsJsonAsync("/api/signin", new
        {
            username = "owenp",
            password = "user password",
            notice = RiskNotice.Wording,
        }).Json();
        App.MfaSecrets["owenp"] = first.GetProperty("setup").Text("secret");
        var after = await page.PostAsJsonAsync("/api/signin/mfa", new
        {
            ticket = first.Text("ticket"),
            code = App.MfaCode("owenp"),
            notice = RiskNotice.Wording,
        }).Json();

        Assert.False(after.TryGetProperty("notice", out _));
        Assert.True(await SignedIn(page));
        Assert.Contains("on the sign-in page", await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());

        // Older words than the notice's own don't count: the notice comes after the password.
        var other = App.RawPage();
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "samh",
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();
        var password = await other.PostAsJsonAsync("/api/signin", new
        {
            username = "samh",
            password = "user password",
            notice = "0000000000000000",
        }).Json();
        App.MfaSecrets["samh"] = password.GetProperty("setup").Text("secret");
        var stale = await other.PostAsJsonAsync("/api/signin/mfa", new
        {
            ticket = password.Text("ticket"),
            code = App.MfaCode("samh"),
            notice = "0000000000000000",
        }).Json();
        Assert.True(stale.TryGetProperty("notice", out _));
        Assert.False(await SignedIn(other));
    }

    [Fact]
    public async Task A_new_wording_says_which_sections_changed_since_the_one_accepted()
    {
        // pkhan accepted an older wording in which sections 2 and 5 read differently.
        var older = RiskNotice.Prints.Select((p, i) => i is 1 or 4 ? "000000000000" : p).ToList();
        File.WriteAllText(Path.Combine(Data, "risk-notice.json"), JsonSerializer.Serialize(new
        {
            people = new[]
            {
                new
                {
                    source = "local",
                    username = "pkhan",
                    wording = "0000000000000000",
                    version = "October 2026",
                    at = DateTime.UtcNow.AddDays(-30),
                    sections = older,
                },
            },
        }));
        var admin = await App.SignedIn();

        var (_, said) = await PastTheCode(admin, "pkhan");
        var notice = said.GetProperty("notice");
        Assert.True(notice.Is("before"));
        Assert.Equal([1, 4], notice.Items("changed").Select(c => c.GetInt32()));
        Assert.Equal(RiskNotice.Prints[0], notice.GetProperty("sections")[0].Text("print"));

        // An account that never accepted any: nothing before, nothing marked.
        var (_, fresh) = await PastTheCode(admin, "lbrown");
        Assert.False(fresh.GetProperty("notice").Is("before"));
        Assert.Empty(fresh.GetProperty("notice").Items("changed"));
    }

    [Fact]
    public async Task Declining_opens_nothing_and_is_logged()
    {
        var admin = await App.SignedIn();
        var (page, said) = await PastTheCode(admin, "kiosk1");
        var ticket = said.Text("ticket");

        var declined = await page.PostAsJsonAsync("/api/signin/notice", new { ticket, accept = false }).Json();
        Assert.True(declined.Is("declined"));
        Assert.False(await SignedIn(page));
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());

        // The ticket is gone with it: accepting afterwards takes signing in again.
        Assert.Equal(HttpStatusCode.BadRequest, await page.PostAsJsonAsync("/api/signin/notice", new { ticket, accept = true }).Status());
        Assert.False(await SignedIn(page));
        Assert.Contains(
            "Declined the Use at your own risk notice",
            await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_code_ticket_and_a_notice_ticket_are_never_each_other()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "desk1",
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();
        var page = App.RawPage();
        var first = await page.PostAsJsonAsync("/api/signin", new { username = "desk1", password = "user password" }).Json();
        var codeTicket = first.Text("ticket");

        // The password's ticket can't skip the code by going straight to the notice.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await page.PostAsJsonAsync("/api/signin/notice", new { ticket = codeTicket, accept = true }).Status());
        Assert.False(await SignedIn(page));

        App.MfaSecrets["desk1"] = first.GetProperty("setup").Text("secret");
        var said = await page.PostAsJsonAsync("/api/signin/mfa", new { ticket = codeTicket, code = App.MfaCode("desk1") }).Json();
        var noticeTicket = said.Text("ticket");

        // And the notice's ticket isn't a code ticket either.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket = noticeTicket, code = App.MfaCode("desk1") }).Status());
        Assert.False(await SignedIn(page));
    }
}
