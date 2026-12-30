using System.Security.Claims;
using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>somebody whose password or company sign-in was right, on the way to a session</summary>
public sealed record Entering(ClaimsPrincipal Principal, string Name, IReadOnlyList<string> Keys)
{
    /// <summary>how the log puts it once they're in</summary>
    public string Title { get; init; } = "Signed in";

    public string? Detail { get; init; }

    /// <summary>the wording of the notice they already accepted on the page</summary>
    public string? Accepted { get; init; }

    /// <summary>Microsoft or Google, when that let them in without its second step</summary>
    public string? Company { get; init; }

    public string Username => Principal.Identity!.Name!;

    public Who Who => Who.Of(Principal);

    /// <summary>goes into the session with everything else about them</summary>
    public void AddClaim(string type, string value) => ((ClaimsIdentity) Principal.Identity!).AddClaim(new Claim(type, value));
}

/// <summary>waiting for a code, or for the notice to be accepted. Secret is the one being set up, encrypted</summary>
public sealed record PendingSignIn(Entering Entering, string? Secret, bool IsNotice, DateTimeOffset Until);

/// <summary>sign-ins between two steps, only the page that sent the password has the ticket</summary>
public sealed class PendingSignIns(TimeProvider clock, SettingsStore secrets)
{
    private const int Most = 1000;
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly Dictionary<string, PendingSignIn> waiting = [];

    /// <summary>gives the ticket for the next step</summary>
    public string Add(Entering entering, string? secret = null, bool isNotice = false)
    {
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var until = clock.GetUtcNow() + Life;
        var kept = secret is null ? null : secrets.Encrypt(secret);
        lock (gate)
        {
            waiting.DropOld(clock.GetUtcNow(), pending => pending.Until, Most);
            waiting[ticket] = new PendingSignIn(entering, kept, isNotice, until);
        }

        return ticket;
    }

    public PendingSignIn? Find(string? ticket)
    {
        if (ticket is null)
        {
            return null;
        }

        lock (gate)
        {
            return waiting.TryGetValue(ticket, out var found) && found.Until >= clock.GetUtcNow() ? found : null;
        }
    }

    public void Remove(string ticket)
    {
        lock (gate)
        {
            waiting.Remove(ticket);
        }
    }

    /// <summary>null when there is none or it can't be read</summary>
    public string? Secret(PendingSignIn pending) => pending.Secret is null ? null : secrets.TryDecrypt(pending.Secret);
}
