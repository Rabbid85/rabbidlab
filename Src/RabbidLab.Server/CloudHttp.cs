using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>every call to Microsoft, whatever goes wrong comes out as a CloudProblem</summary>
public sealed class CloudHttp(HttpMessageHandler? handler = null)
{
    /// <summary>what we say while Microsoft doesn't know the app or its certificate yet</summary>
    public const string NotYet = "Microsoft is still setting up Rabbid Lab's app. Try again in a minute.";

    // a new app's certificate takes a minute or so to reach every sign-in server
    private static readonly string[] NotYetCodes = ["AADSTS700016", "AADSTS7000215", "AADSTS700027"];

    private readonly HttpClient client = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>anchor is the mailbox Exchange routes the call by</summary>
    public Task<JsonElement> Send(HttpMethod method, string url, string token, JsonObject? body = null, string? anchor = null) =>
        Reach(
            async () =>
            {
                using var request = NewRequest(method, url, token);
                if (anchor is not null)
                {
                    request.Headers.TryAddWithoutValidation("X-AnchorMailbox", anchor);
                }

                if (body is not null)
                {
                    request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                }

                using var response = await client.SendAsync(request);
                var text = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    throw new CloudProblem(ErrorIn(response.StatusCode, text));
                }

                return text.Length == 0 ? default : JsonElement.Parse(text);
            },
            CancellationToken.None);

    /// <summary>a form to the sign-in servers</summary>
    public Task<JsonElement> SignIn(string url, Dictionary<string, string> form, CancellationToken stop = default) =>
        Reach(
            async () =>
            {
                using var content = new FormUrlEncodedContent(form);
                using var response = await client.PostAsync(url, content, stop);
                var text = await response.Content.ReadAsStringAsync(stop);
                if (!response.IsSuccessStatusCode)
                {
                    throw new CloudProblem(SignInErrorIn(response.StatusCode, text));
                }

                return JsonElement.Parse(text);
            },
            stop);

    /// <summary>null when there isn't one</summary>
    public Task<byte[]?> Download(string url, string token) =>
        Reach(
            async () =>
            {
                using var request = NewRequest(HttpMethod.Get, url, token);
                using var response = await client.SendAsync(request);
                return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
            },
            CancellationToken.None);

    private static HttpRequestMessage NewRequest(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static async Task<T> Reach<T>(Func<Task<T>> call, CancellationToken stop)
    {
        try
        {
            return await call();
        }
        catch (Exception e) when (IsUnreachable(e) && !stop.IsCancellationRequested)
        {
            throw new CloudUnreachable(e.Message);
        }
    }

    // a timeout is a TaskCanceledException, thanks
    private static bool IsUnreachable(Exception e) =>
        e is HttpRequestException or TaskCanceledException or IOException or JsonException;

    private static string SignInErrorIn(HttpStatusCode code, string text)
    {
        var answer = text.StartsWith('{') ? JsonElement.Parse(text) : default;
        var error = answer.Text("error_description")?.Split('\r', '\n')[0] ?? answer.Text("error") ?? $"HTTP {(int) code}";
        return NotYetCodes.Any(error.Contains) ? NotYet : error;
    }

    private static string ErrorIn(HttpStatusCode code, string text)
    {
        JsonElement answer;
        try
        {
            answer = JsonElement.Parse(text);
        }
        catch (JsonException)
        {
            return code == HttpStatusCode.Forbidden ? "Not allowed." : $"HTTP {(int) code}";
        }

        if (answer.At("error") is not { ValueKind: JsonValueKind.Object } error)
        {
            return answer.Text("message") ?? answer.Text("error_description") ?? $"HTTP {(int) code}";
        }

        var message = error.Text("message") ?? $"HTTP {(int) code}";
        var name = error.Text("code");
        return name is null || message.Contains(name) ? message : $"{message} ({name})";
    }
}
