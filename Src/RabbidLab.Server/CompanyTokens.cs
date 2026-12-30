using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace RabbidLab.Server;

/// <summary>why a company sign-in didn't work, in words for the person who tried</summary>
public sealed class CompanyProblem(string message) : Exception(message);

/// <summary>where a company's sign-in is, and what its tokens say they come from</summary>
internal sealed record CompanyAddresses(string SignIn, string Token, string Keys, string[] Issuers)
{
    private static readonly CompanyAddresses Google = new(
        "https://accounts.google.com/o/oauth2/v2/auth",
        "https://oauth2.googleapis.com/token",
        "https://www.googleapis.com/oauth2/v3/certs",
        ["https://accounts.google.com", "accounts.google.com"]);

    public static CompanyAddresses Of(CompanySetup setup)
    {
        if (setup.Kind != CompanySignIn.Microsoft)
        {
            return Google;
        }

        var tenant = $"https://login.microsoftonline.com/{setup.Tenant}";
        return new CompanyAddresses(
            $"{tenant}/oauth2/v2.0/authorize",
            $"{tenant}/oauth2/v2.0/token",
            $"{tenant}/discovery/v2.0/keys",
            [$"{tenant}/v2.0"]);
    }
}

/// <summary>trades the code a browser came back with for who that is, whatever goes wrong is a CompanyProblem</summary>
public sealed class CompanyTokens(CompanySignIn company, CompanyHttp http, IMemoryCache cache, TimeProvider clock)
{
    private const int LongestReason = 300;

    public async Task<CompanyClaims> Redeem(CompanySetup setup, CompanyFlow flow, string code, CancellationToken stop)
    {
        var token = await AskForToken(setup, flow, code, stop);
        var claims = await Check(setup, flow, token, stop);
        if (setup.Kind == CompanySignIn.Microsoft && !IsSame(claims.Text("tid"), setup.Tenant))
        {
            throw new CompanyProblem("That account is from another Microsoft 365 tenant.");
        }

        var isInWorkspace = IsSame(claims.Text("hd"), setup.Domain) && claims.IsTrue("email_verified");
        if (setup.Kind == CompanySignIn.Google && !isInWorkspace)
        {
            throw new CompanyProblem($"Only {setup.Domain} accounts can sign in here.");
        }

        return CompanyClaims.From(claims);
    }

    /// <summary>their reason, without the trace ids Microsoft puts on the lines under it</summary>
    public static string ReasonIn(string? error, string? description)
    {
        var reason = (description ?? error ?? "no reason given").Split('\r', '\n')[0];
        return reason.Length > LongestReason ? $"{reason[..LongestReason]}…" : reason;
    }

    private async Task<string> AskForToken(CompanySetup setup, CompanyFlow flow, string code, CancellationToken stop)
    {
        var word = CompanySignIn.Word(setup.Kind);
        var secret = company.SecretOf(setup)
            ?? throw new CompanyProblem("The client secret can't be read on this server. Set it up again.");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = setup.ClientId,
            ["client_secret"] = secret,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = setup.Back,
            ["code_verifier"] = flow.Verifier,
        });
        try
        {
            using var response = await http.Client.PostAsync(CompanyAddresses.Of(setup).Token, form, stop);
            var answer = JsonElement.Parse(await response.Content.ReadAsStringAsync(stop));
            if (answer.ValueKind != JsonValueKind.Object)
            {
                throw new CompanyProblem($"{word} sent an answer that isn't JSON.");
            }

            if (!response.IsSuccessStatusCode)
            {
                var reason = ReasonIn(answer.Filled("error"), answer.Filled("error_description"));
                throw new CompanyProblem($"{word} refused the sign-in: {reason}");
            }

            return answer.Filled("id_token") ?? throw new CompanyProblem($"{word} sent no ID token.");
        }
        catch (Exception e) when (IsUnreachable(e))
        {
            throw new CompanyProblem($"Could not reach {word}: {e.Message}");
        }
    }

    private async Task<JsonElement> Check(CompanySetup setup, CompanyFlow flow, string token, CancellationToken stop)
    {
        var expected = new ExpectedToken(CompanyAddresses.Of(setup).Issuers, setup.ClientId, flow.Nonce, clock.GetUtcNow());
        var (claims, problem) = IdToken.Check(token, await ReadKeys(setup, isFresh: false, stop), expected);
        if (problem == IdToken.UnknownKey)
        {
            // they change keys now and then, so look once more
            (claims, problem) = IdToken.Check(token, await ReadKeys(setup, isFresh: true, stop), expected);
        }

        return claims ?? throw new CompanyProblem($"{CompanySignIn.Word(setup.Kind)}'s answer did not check out: {problem}");
    }

    private async Task<JsonElement> ReadKeys(CompanySetup setup, bool isFresh, CancellationToken stop)
    {
        var address = CompanyAddresses.Of(setup).Keys;
        if (!isFresh && cache.TryGetValue(address, out JsonElement kept))
        {
            return kept;
        }

        try
        {
            var keys = JsonElement.Parse(await http.Client.GetStringAsync(address, stop));
            return cache.Set(address, keys, TimeSpan.FromHours(1));
        }
        catch (Exception e) when (IsUnreachable(e))
        {
            throw new CompanyProblem($"Could not read {CompanySignIn.Word(setup.Kind)}'s signing keys: {e.Message}");
        }
    }

    // a timeout is a TaskCanceledException, and a proxy's error page is no json
    private static bool IsUnreachable(Exception e) => e is HttpRequestException or TaskCanceledException or JsonException;

    private static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
