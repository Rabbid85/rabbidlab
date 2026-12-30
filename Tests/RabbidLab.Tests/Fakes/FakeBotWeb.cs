using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace RabbidLab.Tests;

/// <summary>a pretend Slack and Teams: what was sent to each, and what they answer</summary>
public sealed class FakeBotWeb : HttpMessageHandler
{
    public const string Token = "xoxb-made-up";

    private const string BadToken = """{"ok":false,"error":"invalid_auth"}""";

    // the bot is in #general and not in #sales
    private static readonly Dictionary<string, string> Usual = new()
    {
        ["auth.test"] = """{"ok":true,"team":"Contoso","team_id":"T1","user":"labbot"}""",
        ["conversations.list"] = """
            {
              "ok": true,
              "channels": [
                { "id": "C1", "name": "general", "is_member": true, "is_private": false },
                { "id": "C2", "name": "sales", "is_member": false, "is_private": false }
              ],
              "response_metadata": { "next_cursor": "" }
            }
            """,
    };

    public ConcurrentQueue<(string Url, string Body)> Asked { get; } = new();

    /// <summary>what Slack answers instead, by method</summary>
    public Dictionary<string, string> Slack { get; } = [];

    public HttpStatusCode Teams { get; set; } = HttpStatusCode.Accepted;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var address = request.RequestUri!;
        Asked.Enqueue((address.ToString(), await request.Content!.ReadAsStringAsync(stop)));
        if (address.Host != "slack.com")
        {
            return new HttpResponseMessage(Teams);
        }

        var isKnown = request.Headers.Authorization?.Parameter == Token;
        var answer = isKnown ? SlackAnswer(address.Segments[^1]) : BadToken;
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(answer, Encoding.UTF8, "application/json"),
        };
    }

    private string SlackAnswer(string method) =>
        Slack.GetValueOrDefault(method)
        ?? Usual.GetValueOrDefault(method)
        ?? """{"ok":true,"channel":"C1","ts":"15.01"}""";
}
