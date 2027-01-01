using System.Net;

namespace RabbidLab.Server;

/// <summary>posts to discord, teams, slack, ntfy or a webhook</summary>
public sealed class ChannelSender(ConsoleLinks links) : IChannelSender
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    public async Task<string?> Send(string kind, string url, MailNote note, CancellationToken stop)
    {
        try
        {
            using var answer = await Post(kind, url, note, stop);
            return answer.IsSuccessStatusCode ? null : await Why(answer, stop);
        }
        catch (TaskCanceledException)
        {
            return "No response within 15 seconds.";
        }
        catch (HttpRequestException e)
        {
            return $"Could not connect: {e.Message}";
        }
    }

    private async Task<HttpResponseMessage> Post(string kind, string url, MailNote note, CancellationToken stop)
    {
        if (kind == "ntfy")
        {
            // the topic goes in the body, a header can't have an ü in it
            var address = new Uri(url);
            return await Post(address.GetLeftPart(UriPartial.Authority), ChannelCards.Ntfy(address.AbsolutePath.Trim('/'), note), stop);
        }

        if (kind == "discord" && note.Card is { } card)
        {
            var separator = url.Contains('?') ? "&" : "?";
            var withCards = $"{url}{separator}with_components=true";
            var link = links.To(card.Page);
            var answer = await Post(withCards, ChannelCards.Discord(card, link), stop);

            // a webhook that may not send a button still gets the card
            if (answer.StatusCode == HttpStatusCode.BadRequest && link is not null)
            {
                answer.Dispose();
                answer = await Post(withCards, ChannelCards.Discord(card, null), stop);
            }

            if (answer.StatusCode != HttpStatusCode.BadRequest)
            {
                return answer;
            }

            // no new layout for this webhook, the old one always works
            answer.Dispose();
        }
        return await Post(url, ChannelCards.Body(kind, note), stop);
    }

    private static async Task<HttpResponseMessage> Post(string url, object body, CancellationToken stop)
    {
        var answer = await Http.PostAsJsonAsync(url, body, stop);
        var wait = answer.Headers.RetryAfter?.Delta;
        if (answer.StatusCode != HttpStatusCode.TooManyRequests || wait is null || wait > LongestWait)
        {
            return answer;
        }

        answer.Dispose();
        await Task.Delay(wait.Value, stop);
        return await Http.PostAsJsonAsync(url, body, stop);
    }

    private static async Task<string> Why(HttpResponseMessage answer, CancellationToken stop)
    {
        var problem = $"The service returned HTTP {(int) answer.StatusCode} {answer.ReasonPhrase}";
        var text = (await answer.Content.ReadAsStringAsync(stop)).Trim();
        if (text.Length == 0)
        {
            return problem;
        }
        return $"{problem}: {(text.Length > 160 ? text[..160] + "…" : text)}";
    }
}
