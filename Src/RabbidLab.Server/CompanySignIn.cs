using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace RabbidLab.Server;

/// <summary>One company's sign-in as it was set up: Microsoft 365 (an app in one Entra tenant) or Google Workspace (an Internal app for one domain).</summary>
public sealed class CompanySetup
{
    public string Kind { get; set; } = "";
    public string? Tenant { get; set; }
    public string? Domain { get; set; }
    public string ClientId { get; set; } = "";
    public string Secret { get; set; } = ""; // protected
    public string Back { get; set; } = ""; // the address the company sends people back to
    public DateTime At { get; set; }
    public string By { get; set; } = "";
    public string Stamp { get; set; } = ""; // new each time it's saved, so Try it counts only for what it tried
}

/// <summary>What Try it found: who came back, as which account, and whether the company said a second step was done.</summary>
public sealed class CompanyTry
{
    public string Stamp { get; set; } = "";
    public DateTime At { get; set; }
    public string By { get; set; } = "";
    public bool Ok { get; set; }
    public string? Email { get; set; }
    public string? Account { get; set; }
    public string? Step { get; set; } // "done", "skipped", or "unsaid" when the answer has no amr at all
    public string? Problem { get; set; }
}

/// <summary>A Google account linked to an AD account at its first sign-in.</summary>
public sealed class CompanyLink
{
    public string Username { get; set; } = "";
    public string? Email { get; set; }
}

/// <summary>What company.json holds.</summary>
public sealed class CompanyFile
{
    public CompanySetup? Live { get; set; } // signs people in; null while it is off
    public CompanySetup? Draft { get; set; } // being set up: Try it uses it, Turn on makes it Live
    public CompanyTry? Tried { get; set; }
    public Dictionary<string, CompanyLink> Links { get; set; } = []; // Google's ID for an account
    public Dictionary<string, DateTime> Used { get; set; } = []; // who has signed in with it, and when last
    public HashSet<string> People { get; set; } = []; // the accounts set to sign in with it, in lower case
}

public sealed class CompanyHttp(HttpMessageHandler? handler = null)
{
    public HttpClient Client { get; } = handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(20) } : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
}

public sealed class CompanyProblem(string message) : Exception(message);

/// <summary>Signing in with the company's Microsoft 365 or Google Workspace: OpenID Connect, code flow with PKCE, from our own page. The company only says who someone is; Rabbid Lab still decides who gets in.</summary>
public sealed partial class CompanySignIn(DataFolder folder, IDataProtectionProvider protection, CompanyHttp http, IMemoryCache cache, TimeProvider clock)
{
    public const string Microsoft = "microsoft";
    public const string Google = "google";
    public const string BackPath = "/api/signin/company/back";
    public static readonly string Cookie = SignIn.Cookie + "-co";
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Skew = TimeSpan.FromMinutes(5);
    private const int MostFlows = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<CompanyFile> file = folder.Json<CompanyFile>("company.json", Json, watch: true);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.CompanySignIn");
    private readonly Lock gate = new();
    private readonly Dictionary<string, Flow> flows = [];
    private readonly Dictionary<string, Outcome> outcomes = [];

    /// <summary>A sign-in on its way to the company and back: tied to the browser that started it.</summary>
    private sealed record Flow(string Browser, string Verifier, string Nonce, string? Trying, string Stamp, DateTimeOffset Until);

    /// <summary>What came back, waiting for the sign-in page to pick it up.</summary>
    public sealed record Outcome(string? Problem, ClaimsPrincipal? Principal, string? Shown, bool Done, string Kind, DateTimeOffset Until);

    public static string Name(string kind) => kind == Microsoft ? "Microsoft 365" : "Google Workspace";

    public static string Word(string kind) => kind == Microsoft ? "Microsoft" : "Google";

    [GeneratedRegex(@"^S-1-5-21-\d{1,10}-\d{1,10}-\d{1,10}-\d{1,10}$")]
    public static partial Regex SidShape();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$")]
    private static partial Regex DomainShape();

    [GeneratedRegex(@"^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com$")]
    private static partial Regex GoogleClientShape();

    public CompanyFile Now() => file.Read();

    /// <summary>The setup that signs people in, or null while it is off.</summary>
    public CompanySetup? Live => file.Read().Live;

    /// <summary>Why this setup won't do, or null. The secret may be left empty to keep the one saved for the same app.</summary>
    public static string? Problem(string? kind, string? tenant, string? domain, string? clientId, string? secret, bool keeps)
    {
        if (kind is not (Microsoft or Google))
        {
            return "Select Microsoft 365 or Google Workspace.";
        }
        if (kind == Microsoft && !Guid.TryParse(tenant?.Trim(), out _))
        {
            return "Enter the tenant ID: the Directory (tenant) ID on the app's Overview page in Entra.";
        }
        if (kind == Google && !DomainShape().IsMatch(domain?.Trim().ToLowerInvariant() ?? ""))
        {
            return "Enter your Workspace domain, such as amw.com.";
        }
        var id = clientId?.Trim() ?? "";
        if (kind == Microsoft ? !Guid.TryParse(id, out _) : !GoogleClientShape().IsMatch(id))
        {
            return kind == Microsoft ? "Enter the client ID: the Application (client) ID on the app's Overview page in Entra."
                : "Enter the client ID, which ends in .apps.googleusercontent.com.";
        }
        if (string.IsNullOrWhiteSpace(secret) && !keeps)
        {
            return "Enter the client secret.";
        }
        return secret?.Length > 512 ? "The client secret is too long." : null;
    }

    /// <summary>Saves what is being set up. It signs nobody in until Try it works and it is turned on.</summary>
    public CompanySetup SaveDraft(string kind, string? tenant, string? domain, string clientId, string? secret, string back, string by)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var id = clientId.Trim().ToLowerInvariant();
            // An empty secret keeps the one already saved for the same app, so renewing other details doesn't mean typing it again.
            var kept = new[] { f.Draft, f.Live }.FirstOrDefault(s => s is not null && s.Kind == kind && s.ClientId == id)?.Secret;
            f.Draft = new CompanySetup
            {
                Kind = kind, Tenant = kind == Microsoft ? Guid.Parse(tenant!.Trim()).ToString() : null, Domain = kind == Google ? domain!.Trim().ToLowerInvariant() : null,
                ClientId = id, Secret = string.IsNullOrWhiteSpace(secret) ? kept ?? "" : protector.Protect(secret.Trim()), Back = back,
                At = clock.GetUtcNow().UtcDateTime, By = by, Stamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)),
            };
            f.Tried = null;
            file.Save(f);
            return f.Draft;
        }
    }

    /// <summary>Whether the draft may be turned on by this person now: Try it worked for it, by them, in the last 30 minutes. Null when it may, otherwise why not.</summary>
    public string? Unready(string by)
    {
        var f = file.Read();
        if (f.Draft is not { } d)
        {
            return "Set it up first.";
        }
        if (f.Tried is not { Ok: true } t || t.Stamp != d.Stamp || !string.Equals(t.By, by, StringComparison.OrdinalIgnoreCase)
            || clock.GetUtcNow().UtcDateTime - t.At > TimeSpan.FromMinutes(30))
        {
            return "Use Try it first, with your own account. Turn on works for 30 minutes after it signs you in.";
        }
        return null;
    }

    /// <summary>Turns the draft on. It switches nobody: each account is set to it afterwards (Set). A new secret for the company that was on keeps who was set to it.</summary>
    public CompanySetup TurnOn()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var draft = f.Draft ?? throw new InvalidOperationException("Nothing is set up.");
            if (f.Live?.Kind != draft.Kind)
            {
                f.People = [];
            }
            f.Live = draft;
            f.Draft = null;
            f.Tried = null;
            file.Save(f);
            return f.Live;
        }
    }

    /// <summary>Turns it off and forgets the setup, and every account is back on its password. Links to Google accounts stay, so turning it on again keeps who is who.</summary>
    public CompanySetup? TurnOff()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var was = f.Live;
            f.Live = null;
            f.Draft = null;
            f.Tried = null;
            f.People = [];
            file.Save(f);
            return was;
        }
    }

    /// <summary>Whether this AD account signs in with the company and not with its password: only while it is on, and only when the account is set to it.</summary>
    public bool Uses(string username)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            return f.Live is not null && f.People.Contains(username.ToLowerInvariant());
        }
    }

    /// <summary>The accounts set to it, in lower case. Nobody while it is off.</summary>
    public IReadOnlySet<string> People()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            return f.Live is null ? new HashSet<string>() : [.. f.People];
        }
    }

    /// <summary>Sets accounts to the company's sign-in, or back to their password. Answers the ones it changed.</summary>
    public IReadOnlyList<string> Set(IEnumerable<string> usernames, bool company)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var changed = usernames.Where(u => company ? f.People.Add(u.ToLowerInvariant()) : f.People.Remove(u.ToLowerInvariant())).ToList();
            file.Save(f);
            return changed;
        }
    }

    /// <summary>When this account last signed in with it, or null if it never has.</summary>
    public DateTime? LastUsed(string username)
    {
        lock (file.Gate)
        {
            return file.Read().Used.TryGetValue(username.ToLowerInvariant(), out var at) ? at : null;
        }
    }

    /// <summary>Someone signed in with it.</summary>
    public void Used(string username)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            f.Used[username.ToLowerInvariant()] = clock.GetUtcNow().UtcDateTime;
            file.Save(f);
        }
    }

    /// <summary>The account this Google account signs in as, if it was linked before.</summary>
    public CompanyLink? LinkOf(string sub) => file.Read().Links.GetValueOrDefault(sub);

    /// <summary>Whether another Google account is already linked to this AD account.</summary>
    public bool LinkedElsewhere(string username, string sub) =>
        file.Read().Links.Any(l => l.Key != sub && string.Equals(l.Value.Username, username, StringComparison.OrdinalIgnoreCase));

    public void Link(string sub, string username, string? email)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            f.Links[sub] = new CompanyLink { Username = username, Email = email };
            file.Save(f);
        }
    }

    public void Record(CompanyTry tried)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Draft?.Stamp == tried.Stamp)
            {
                f.Tried = tried;
                file.Save(f);
            }
        }
    }

    /// <summary>Starts a sign-in (or Try it, for whom) with this setup: the company's address to send the browser to, and the value for its cookie.</summary>
    public (string Url, string Browser) Start(CompanySetup setup, string? trying)
    {
        var state = Random(32);
        var verifier = Random(32);
        var nonce = Random(16);
        // A new value each start: an older tab still waiting gets "timed out" rather than this one's answer.
        var browser = Random(32);
        lock (gate)
        {
            Prune(flows, f => f.Until);
            flows[state] = new Flow(browser, verifier, nonce, trying, setup.Stamp, clock.GetUtcNow() + Life);
        }
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var q = new Dictionary<string, string>
        {
            ["client_id"] = setup.ClientId, ["response_type"] = "code", ["redirect_uri"] = setup.Back, ["scope"] = "openid profile email",
            ["state"] = state, ["nonce"] = nonce, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["prompt"] = "select_account",
        };
        if (setup.Kind == Microsoft)
        {
            q["response_mode"] = "query";
        }
        else
        {
            q["hd"] = setup.Domain!; // only accounts in the Workspace domain are offered
        }
        var at = setup.Kind == Microsoft ? $"https://login.microsoftonline.com/{setup.Tenant}/oauth2/v2.0/authorize" : "https://accounts.google.com/o/oauth2/v2/auth";
        return (at + "?" + string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")), browser);
    }

    /// <summary>The flow a callback belongs to, taken once, and only from the browser that started it. Null when it is unknown, timed out or from another browser.</summary>
    public (string? Trying, string Stamp, string Verifier, string Nonce)? Take(string? state, string? browser)
    {
        if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(browser))
        {
            return null;
        }
        lock (gate)
        {
            if (!flows.Remove(state, out var f) || f.Until < clock.GetUtcNow()
                || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(f.Browser), Encoding.ASCII.GetBytes(browser)))
            {
                return null;
            }
            return (f.Trying, f.Stamp, f.Verifier, f.Nonce);
        }
    }

    /// <summary>Keeps what came back for the sign-in page, which picks it up with the same cookie.</summary>
    public void Keep(string browser, string? problem, string kind, ClaimsPrincipal? principal = null, string? shown = null, bool done = false)
    {
        lock (gate)
        {
            Prune(outcomes, o => o.Until);
            outcomes[browser] = new Outcome(problem, principal, shown, done, kind, clock.GetUtcNow() + Life);
        }
    }

    public Outcome? Collect(string? browser)
    {
        if (string.IsNullOrEmpty(browser))
        {
            return null;
        }
        lock (gate)
        {
            return outcomes.Remove(browser, out var o) && o.Until >= clock.GetUtcNow() ? o : null;
        }
    }

    /// <summary>Trades the code for the ID token and checks it: signature, issuer, audience, times, nonce, and the tenant or domain. Throws CompanyProblem with what to tell the person.</summary>
    public async Task<JsonObject> Redeem(CompanySetup setup, string code, string verifier, string nonce, CancellationToken stop)
    {
        var word = Word(setup.Kind);
        string secret;
        try
        {
            secret = protector.Unprotect(setup.Secret);
        }
        catch (CryptographicException)
        {
            throw new CompanyProblem("The client secret can't be read on this server. Set it up again.");
        }
        var to = setup.Kind == Microsoft ? $"https://login.microsoftonline.com/{setup.Tenant}/oauth2/v2.0/token" : "https://oauth2.googleapis.com/token";
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = setup.ClientId, ["client_secret"] = secret, ["grant_type"] = "authorization_code", ["code"] = code,
            ["redirect_uri"] = setup.Back, ["code_verifier"] = verifier,
        });
        JsonObject answer;
        try
        {
            using var r = await http.Client.PostAsync(to, form, stop);
            answer = JsonNode.Parse(await r.Content.ReadAsStringAsync(stop)) as JsonObject ?? throw new CompanyProblem($"{word} sent an answer that isn't JSON.");
            if (!r.IsSuccessStatusCode)
            {
                throw new CompanyProblem($"{word} refused the sign-in: {Said(answer)}");
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new CompanyProblem($"Could not reach {word}: {e.Message}");
        }
        var token = Text(answer, "id_token") ?? throw new CompanyProblem($"{word} sent no ID token.");
        var issuers = setup.Kind == Microsoft ? [$"https://login.microsoftonline.com/{setup.Tenant}/v2.0"] : new[] { "https://accounts.google.com", "accounts.google.com" };
        var (claims, problem) = Check(token, await Keys(setup, false, stop), issuers, setup.ClientId, nonce, clock.GetUtcNow());
        if (problem == UnknownKey)
        {
            // Keys are rotated now and then: one fresh look before giving up.
            (claims, problem) = Check(token, await Keys(setup, true, stop), issuers, setup.ClientId, nonce, clock.GetUtcNow());
        }
        if (claims is null)
        {
            throw new CompanyProblem($"{word}'s answer did not check out: {problem}");
        }
        if (setup.Kind == Microsoft && !string.Equals(Text(claims, "tid"), setup.Tenant, StringComparison.OrdinalIgnoreCase))
        {
            throw new CompanyProblem("That account is from another Microsoft 365 tenant.");
        }
        if (setup.Kind == Google && (!string.Equals(Text(claims, "hd"), setup.Domain, StringComparison.OrdinalIgnoreCase) || claims["email_verified"]?.GetValueKind() != JsonValueKind.True))
        {
            throw new CompanyProblem($"Only {setup.Domain} accounts can sign in here.");
        }
        return claims;
    }

    /// <summary>"done" when the company's answer says a second step was done, "skipped" when it says how they signed in without one, "unsaid" when it doesn't say.</summary>
    public static string Step(JsonObject claims) =>
        claims["amr"] is not JsonArray amr ? "unsaid"
        : amr.Any(a => a is JsonValue v && v.TryGetValue<string>(out var s) && s == "mfa") ? "done" : "skipped";

    /// <summary>The email the company gives for the account: Microsoft's preferred_username or email, Google's email.</summary>
    public static string? Email(JsonObject claims) => Text(claims, "email") ?? Text(claims, "preferred_username") ?? Text(claims, "upn");

    private const string UnknownKey = "it is signed with a key that isn't listed.";

    private async Task<JsonObject?> Keys(CompanySetup setup, bool fresh, CancellationToken stop)
    {
        var at = setup.Kind == Microsoft ? $"https://login.microsoftonline.com/{setup.Tenant}/discovery/v2.0/keys" : "https://www.googleapis.com/oauth2/v3/certs";
        if (!fresh && cache.TryGetValue(at, out JsonObject? kept))
        {
            return kept;
        }
        try
        {
            var keys = JsonNode.Parse(await http.Client.GetStringAsync(at, stop)) as JsonObject;
            cache.Set(at, keys, TimeSpan.FromHours(1));
            return keys;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new CompanyProblem($"Could not read {Word(setup.Kind)}'s signing keys: {e.Message}");
        }
    }

    /// <summary>An ID token's claims once its RS256 signature, issuer, audience, times and nonce check out; otherwise why not.</summary>
    public static (JsonObject? Claims, string? Problem) Check(string token, JsonObject? keys, IReadOnlyCollection<string> issuers, string audience, string nonce, DateTimeOffset now)
    {
        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return (null, "it is not a signed token.");
        }
        JsonObject head, body;
        byte[] signature;
        try
        {
            head = JsonNode.Parse(Unbase64Url(parts[0])) as JsonObject ?? throw new FormatException();
            body = JsonNode.Parse(Unbase64Url(parts[1])) as JsonObject ?? throw new FormatException();
            signature = Unbase64Url(parts[2]);
        }
        catch (Exception x) when (x is FormatException or JsonException)
        {
            return (null, "it can't be read.");
        }
        // Only RS256: never "none", and never a shared secret the client also knows.
        if (Text(head, "alg") != "RS256")
        {
            return (null, "it is not signed with RS256.");
        }
        var kid = Text(head, "kid");
        if (kid is null || (keys?["keys"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(k => Text(k, "kid") == kid && Text(k, "kty") == "RSA") is not { } key
            || Text(key, "n") is not { } n || Text(key, "e") is not { } e)
        {
            return (null, UnknownKey);
        }
        try
        {
            using var rsa = RSA.Create(new RSAParameters { Modulus = Unbase64Url(n), Exponent = Unbase64Url(e) });
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            {
                return (null, "its signature is wrong.");
            }
        }
        catch (Exception x) when (x is CryptographicException or FormatException)
        {
            return (null, "its signing key can't be used.");
        }
        if (Text(body, "iss") is not { } iss || !issuers.Contains(iss))
        {
            return (null, "it was issued by someone else.");
        }
        var aud = body["aud"] switch
        {
            JsonArray a => [.. a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "")],
            JsonValue v when v.TryGetValue<string>(out var s) => new[] { s },
            _ => [],
        };
        // Several audiences only with this app as the one it was given to.
        if (!aud.Contains(audience) || aud.Length > 1 && Text(body, "azp") != audience)
        {
            return (null, "it was meant for another app.");
        }
        if (Seconds(body, "exp") is not { } exp || DateTimeOffset.FromUnixTimeSeconds(exp) < now - Skew)
        {
            return (null, "it has expired.");
        }
        if (Seconds(body, "nbf") is { } nbf && DateTimeOffset.FromUnixTimeSeconds(nbf) > now + Skew || Seconds(body, "iat") is { } iat && DateTimeOffset.FromUnixTimeSeconds(iat) > now + Skew)
        {
            return (null, "it is not valid yet.");
        }
        if (Text(body, "nonce") is not { } said || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(said), Encoding.UTF8.GetBytes(nonce)))
        {
            return (null, "it was made for another sign-in.");
        }
        return (body, null);
    }

    public static string? Text(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static long? Seconds(JsonObject o, string name) =>
        o[name] is not JsonValue v ? null : v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? (long) d : null;

    // What a company's refusal says, short and plain: its description without the trace and correlation lines Microsoft adds.
    private static string Said(JsonObject answer)
    {
        var said = Text(answer, "error_description") ?? Text(answer, "error") ?? "no reason given";
        said = said.Split(['\r', '\n'])[0];
        return said.Length > 300 ? said[..300] + "…" : said;
    }

    /// <summary>What a company's error on the way back says, as above.</summary>
    public static string Said(string? error, string? description)
    {
        var said = (description ?? error ?? "no reason given").Split(['\r', '\n'])[0];
        return said.Length > 300 ? said[..300] + "…" : said;
    }

    private static string Random(int bytes) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Unbase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
    }

    // Expired ones go, then the oldest past the limit: a start costs nothing, so their number is capped.
    private void Prune<T>(Dictionary<string, T> all, Func<T, DateTimeOffset> until)
    {
        var now = clock.GetUtcNow();
        foreach (var k in all.Where(p => until(p.Value) < now).Select(p => p.Key).ToList())
        {
            all.Remove(k);
        }
        foreach (var k in all.OrderBy(p => until(p.Value)).Take(Math.Max(0, all.Count - MostFlows + 1)).Select(p => p.Key).ToList())
        {
            all.Remove(k);
        }
    }

    /// <summary>The address the company sends this browser back to, from the address it opened the console at. Null unless it is HTTPS, or plain HTTP on this computer (Microsoft and Google take nothing else).</summary>
    public static string? BackFor(HttpRequest request)
    {
        var host = request.Host;
        if (!host.HasValue)
        {
            return null;
        }
        var local = host.Host is "localhost" or "127.0.0.1" or "[::1]";
        return request.IsHttps || local ? $"{request.Scheme}://{host.Value}{BackPath}" : null;
    }

    /// <summary>The origin of a back address, to send a browser that opened the console elsewhere to the one the company knows.</summary>
    public static string Origin(string back) => back[..^BackPath.Length];
}
