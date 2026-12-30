using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>the web calls the connectors make, so a test can answer instead of the app</summary>
public sealed class AppHttp(HttpMessageHandler? handler = null)
{
    private const int LongestReason = 300;

    public HttpClient Client { get; } = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>sends json and gives back json. a refusal is an AppProblem with what the app said</summary>
    public async Task<JsonElement> Send(HttpRequestMessage request, CancellationToken stop)
    {
        using var sent = request;
        var host = sent.RequestUri!.Host;
        using var response = await Client.SendAsync(sent, stop);
        var text = await ReadText(response, stop);
        if (!response.IsSuccessStatusCode)
        {
            var reason = Reason(text);
            throw new AppProblem($"{host} answered {(int) response.StatusCode}{(reason.Length > 0 ? $": {reason}" : "")}");
        }

        if (text.Length == 0)
        {
            return default;
        }

        return Parse(text) ?? throw new AppProblem($"{host} did not answer with JSON.");
    }

    public static HttpRequestMessage Request(HttpMethod method, string url, string? token, JsonObject? body = null, string type = "application/json")
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/json, application/scim+json");
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, type);
        }

        return request;
    }

    /// <summary>json is always utf-8, whatever the header says. some say utf8, and .NET falls over that one</summary>
    public static async Task<string> ReadText(HttpResponseMessage response, CancellationToken stop)
    {
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(stop));
        return await reader.ReadToEndAsync(stop);
    }

    /// <summary>null when it isn't json</summary>
    public static JsonElement? Parse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // scim calls it detail, google error.message
    private static string Reason(string text)
    {
        if (Parse(text) is not { } answer)
        {
            return "";
        }

        var reason = AppJson.FirstOf(answer.Value("detail"), answer.Value("error", "message"), answer.Value("error_description"));
        return reason[..Math.Min(reason.Length, LongestReason)];
    }
}
