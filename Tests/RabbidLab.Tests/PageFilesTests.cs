using System.Net;
using System.Text.RegularExpressions;

namespace RabbidLab.Tests;

/// <summary>what a browser may keep of the pages, and how small they come over</summary>
public sealed class PageFilesTests : IDisposable
{
    private readonly string data = Directory.CreateTempSubdirectory("rabbidlab-").FullName;
    private readonly TestApp app;

    public PageFilesTests() => app = new TestApp(data);

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, true);
    }

    private async Task<string> Link(string file)
    {
        var html = await app.RawPage().GetStringAsync("/signin.html");
        return Regex.Match(html, $"\"(Assets/{file}\\?v=[0-9A-F]{{16}})\"").Groups[1].Value;
    }

    [Fact]
    public async Task Every_script_and_style_on_a_page_has_its_version()
    {
        var html = await app.RawPage().GetStringAsync("/signin.html");

        var links = Regex.Matches(html, "\\s(?:src|href)=\"(Assets/[^\"]+)\"").Select(link => link.Groups[1].Value).ToList();

        Assert.NotEmpty(links);
        Assert.All(links, link => Assert.Matches("\\?v=[0-9A-F]{16}$", link));
    }

    [Theory]
    [InlineData("signin.js")]
    [InlineData("themes.css")]
    [InlineData("edition.css")]
    public async Task A_file_asked_for_by_its_version_is_kept(string file)
    {
        var link = await Link(file);

        var answer = await app.RawPage().GetAsync("/" + link);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(TimeSpan.FromDays(365), answer.Headers.CacheControl?.MaxAge);
    }

    [Theory]
    [InlineData("/Assets/signin.js")]
    [InlineData("/Assets/signin.js?v=0123456789ABCDEF")]
    [InlineData("/Assets/themes.css?v=0123456789ABCDEF")]
    [InlineData("/signin.html")]
    public async Task Without_the_right_version_it_is_asked_for_each_time(string address)
    {
        var answer = await app.RawPage().GetAsync(address);

        Assert.True(answer.Headers.CacheControl?.NoCache);
        Assert.Null(answer.Headers.CacheControl?.MaxAge);
    }

    [Fact]
    public async Task A_page_that_has_not_changed_is_not_sent_again()
    {
        var browser = app.RawPage();
        var first = await browser.GetAsync("/signin.html");
        var request = new HttpRequestMessage(HttpMethod.Get, "/signin.html");
        request.Headers.IfNoneMatch.Add(first.Headers.ETag!);

        var second = await browser.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Theory]
    [InlineData("/signin.html", true)]
    [InlineData("/Assets/console.js", true)]
    [InlineData("/Assets/console.css", true)]
    [InlineData("/api/signin", false)]
    public async Task Files_come_zipped_and_answers_do_not(string address, bool zipped)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, br");

        var answer = await app.RawPage().SendAsync(request);

        Assert.Equal(zipped, answer.Content.Headers.ContentEncoding.Count > 0);
    }
}
