using System.Net;
using System.Text;

namespace RabbidLab.Tests;

/// <summary>a form with an empty entry in one of its lists is answered, not a server error</summary>
public sealed class EmptyEntriesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-empty-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public EmptyEntriesTests()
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
            // the temp folder gets cleaned up anyway
        }
    }

    [Theory]
    [InlineData("/api/devices/watch", """{ "name": "Game", "matches": [null, { "by": "name", "value": "game.exe" }] }""", HttpStatusCode.OK)]
    [InlineData("/api/event-alerts/rules", """{ "event": "dev.program", "name": "Seen", "conditions": [null] }""", HttpStatusCode.OK)]
    [InlineData("/api/jobs", """{ "name": "Hello", "steps": [null, { "kind": "message", "pick": "Hello" }], "all": true, "when": "hand" }""", HttpStatusCode.OK)]
    [InlineData("/api/jobs", """{ "name": "Nothing", "steps": [null], "all": true, "when": "hand" }""", HttpStatusCode.BadRequest)]
    [InlineData("/api/people/jobs", """{ "name": "Leaver", "fields": [null], "steps": [null, { "kind": "disable", "values": {} }] }""", HttpStatusCode.OK)]
    [InlineData("/api/people/flows", """{ "name": "Leaver", "on": true, "when": "hand", "jobs": [null] }""", HttpStatusCode.BadRequest)]
    [InlineData("/api/imaging/setups", """{ "name": "Office", "blocks": [null, { "name": "Basics", "steps": [null] }] }""", HttpStatusCode.BadRequest)]
    [InlineData("/api/ad/settings", "{}", HttpStatusCode.Conflict)]
    [InlineData("/api/ad/users/megan/groups", """{ "add": [null], "remove": [null] }""", HttpStatusCode.OK)]
    [InlineData("/api/sensors", """{ "name": "Gateway", "kind": "ping", "target": "192.0.2.1", "tags": [null, "office"] }""", HttpStatusCode.OK)]
    public async Task An_empty_entry_in_a_list_is_left_out(string url, string form, HttpStatusCode expected)
    {
        var admin = await app.SignedIn();
        await TestApp.Confirm(admin, "correct horse");

        var answer = await admin.PostAsync(url, new StringContent(form, Encoding.UTF8, "application/json"));

        Assert.True(expected == answer.StatusCode, $"{(int) answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
    }
}
