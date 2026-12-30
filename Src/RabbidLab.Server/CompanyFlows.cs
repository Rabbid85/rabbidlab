using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>a browser on its way to the company and back. Trying is who pressed Try it, Stamp the setup it left with</summary>
public sealed record CompanyFlow(
    string Browser,
    string Verifier,
    string Nonce,
    string? Trying,
    string Stamp,
    DateTimeOffset Until);

/// <summary>what came back, for the sign-in page to pick up. With a Problem there's nobody in it</summary>
public sealed record CompanyOutcome(string Kind, string? Problem = null)
{
    public ClaimsPrincipal? Principal { get; init; }

    public string Name { get; init; } = "";

    /// <summary>the company asked for its second step, so we don't ask for ours</summary>
    public bool IsDone { get; init; }

    public DateTimeOffset Until { get; init; }
}

/// <summary>the way to the company and back, held together by a cookie only that browser has</summary>
public sealed class CompanyFlows(TimeProvider clock)
{
    public const string BackPath = "/api/signin/company/back";

    // starting one costs nothing, so there's a limit on how many we keep
    private const int Most = 2000;

    public static readonly string Cookie = $"{SignIn.Cookie}-co";
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly Dictionary<string, CompanyFlow> flows = [];
    private readonly Dictionary<string, CompanyOutcome> outcomes = [];

    /// <summary>where the company may send this browser back to, null when it's not an address Microsoft and Google take</summary>
    public static string? BackFor(HttpRequest request)
    {
        if (!request.Host.HasValue)
        {
            return null;
        }

        var isHere = request.Host.Host is "localhost" or "127.0.0.1" or "[::1]";
        return request.IsHttps || isHere ? $"{request.Scheme}://{request.Host.Value}{BackPath}" : null;
    }

    /// <summary>https://console.contoso.com out of the address above</summary>
    public static string OriginOf(string back) => back[..^BackPath.Length];

    /// <summary>gives the company's sign-in page, and what goes in the browser's cookie</summary>
    public (string Url, string Browser) Start(CompanySetup setup, string? trying)
    {
        // new every time, a tab from before gets told its time ran out and not this one's answer
        var browser = Random(32);
        var state = Random(32);
        var now = clock.GetUtcNow();
        var flow = new CompanyFlow(browser, Random(32), Random(16), trying, setup.Stamp, now + Life);
        lock (gate)
        {
            flows.DropOld(now, old => old.Until, Most);
            flows[state] = flow;
        }

        return (SignInPage(setup, flow, state), browser);
    }

    /// <summary>works once, and only for the browser that left with it</summary>
    public CompanyFlow? Take(string? state, string? browser)
    {
        if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(browser))
        {
            return null;
        }

        lock (gate)
        {
            return flows.Remove(state, out var flow) && flow.Until >= clock.GetUtcNow() && SecretText.Same(flow.Browser, browser)
                ? flow
                : null;
        }
    }

    public void Keep(string browser, CompanyOutcome outcome)
    {
        var now = clock.GetUtcNow();
        lock (gate)
        {
            outcomes.DropOld(now, old => old.Until, Most);
            outcomes[browser] = outcome with { Until = now + Life };
        }
    }

    /// <summary>works once too</summary>
    public CompanyOutcome? Collect(string? browser)
    {
        if (string.IsNullOrEmpty(browser))
        {
            return null;
        }

        lock (gate)
        {
            return outcomes.Remove(browser, out var outcome) && outcome.Until >= clock.GetUtcNow() ? outcome : null;
        }
    }

    private static string SignInPage(CompanySetup setup, CompanyFlow flow, string state)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = setup.ClientId,
            ["response_type"] = "code",
            ["redirect_uri"] = setup.Back,
            ["scope"] = "openid profile email",
            ["state"] = state,
            ["nonce"] = flow.Nonce,
            ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(flow.Verifier))),
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        if (setup.Kind == CompanySignIn.Microsoft)
        {
            query["response_mode"] = "query";
        }
        else
        {
            // Google only offers accounts of that domain then
            query["hd"] = setup.Domain!;
        }

        var parts = query.Select(part => $"{part.Key}={Uri.EscapeDataString(part.Value)}");
        return $"{CompanyAddresses.Of(setup).SignIn}?{string.Join('&', parts)}";
    }

    private static string Random(int bytes) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(bytes));
}
