using System.Text.Json;

namespace RabbidLab.Tests;

/// <summary>types the MFA code and accepts the notice, as a person does while signing in</summary>
public sealed class AutoMfa(TestApp app) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        // read before it is sent, its content is gone afterwards
        var form = request.Content is null ? null : await request.Content.ReadAsStringAsync(stop);
        var answer = await base.SendAsync(request, stop);
        if (!IsSignIn(request) || !answer.IsSuccessStatusCode)
        {
            return answer;
        }

        await answer.Content.LoadIntoBufferAsync(stop);
        var step = await StepOf(answer);
        if (step.TryGetProperty("mfa", out var kind) && AccountOf(step, kind.GetString()!, form) is { } account)
        {
            answer = await Answer(request, "/api/signin/mfa", new { ticket = step.Text("ticket"), code = app.MfaCode(account) }, stop);
            if (!answer.IsSuccessStatusCode)
            {
                return answer;
            }

            await answer.Content.LoadIntoBufferAsync(stop);
            step = await StepOf(answer);
        }

        if (step.TryGetProperty("notice", out _))
        {
            answer = await Answer(request, "/api/signin/notice", new { ticket = step.Text("ticket"), accept = true }, stop);
        }

        return answer;
    }

    private static bool IsSignIn(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        return request.Method == HttpMethod.Post
            && (path is "/api/signin" or "/api/signin/mfa" || path.StartsWith("/api/setup/", StringComparison.Ordinal));
    }

    /// <summary>whose code to type, null for a test that set MFA up itself and types its own</summary>
    private string? AccountOf(JsonElement step, string kind, string? form)
    {
        if (kind == "setup")
        {
            var setup = step.GetProperty("setup");
            var account = setup.Text("account");
            app.MfaSecrets[account.ToLowerInvariant()] = setup.Text("secret");
            return account;
        }

        var username = form is null ? "" : JsonSerializer.Deserialize<JsonElement>(form).Text("username");
        if (username.StartsWith(@".\", StringComparison.Ordinal))
        {
            username = username[2..];
        }

        return app.MfaSecrets.ContainsKey(username.ToLowerInvariant()) ? username : null;
    }

    private static async Task<JsonElement> StepOf(HttpResponseMessage answer)
    {
        var body = await answer.Content.ReadAsStringAsync();
        return body.StartsWith('{') ? JsonSerializer.Deserialize<JsonElement>(body) : JsonSerializer.SerializeToElement(new { });
    }

    private Task<HttpResponseMessage> Answer(HttpRequestMessage first, string path, object form, CancellationToken stop)
    {
        var next = new HttpRequestMessage(HttpMethod.Post, new Uri(first.RequestUri!, path)) { Content = JsonContent.Create(form) };
        foreach (var header in first.Headers)
        {
            next.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        return base.SendAsync(next, stop);
    }
}
