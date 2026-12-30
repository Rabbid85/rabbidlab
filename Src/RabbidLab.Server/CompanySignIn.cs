using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

public sealed record CompanySetupForm(string? Kind, string? Tenant, string? Domain, string? ClientId, string? Secret);

/// <summary>signing in with Microsoft 365 or Google Workspace. They only say who somebody is, who gets in is still up to us</summary>
public sealed partial class CompanySignIn(DataFolder folder, IDataProtectionProvider protection, TimeProvider clock)
{
    public const string Microsoft = "microsoft";
    public const string Google = "google";

    /// <summary>the claim of a session that came in this way, microsoft or google</summary>
    public const string Via = "via";

    private const int LongestSecret = 512;

    private static readonly TimeSpan TryGoodFor = TimeSpan.FromMinutes(30);

    private readonly JsonFile<CompanyFile> file = folder.Json<CompanyFile>("company.json", JsonStyle.Indented, watch: true);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.CompanySignIn");

    /// <summary>null while it's off</summary>
    public CompanySetup? Live => file.Read().Live;

    public static string Name(string kind) => kind == Microsoft ? "Microsoft 365" : "Google Workspace";

    public static string Word(string kind) => kind == Microsoft ? "Microsoft" : "Google";

    /// <summary>null when they came in with a password</summary>
    public static string? KindOf(ClaimsPrincipal principal) => principal.FindFirstValue(Via);

    [GeneratedRegex(@"^S-1-5-21-\d{1,10}-\d{1,10}-\d{1,10}-\d{1,10}$")]
    public static partial Regex SidShape();

    public CompanyFile Read() => file.Read();

    /// <summary>null when the draft is saved, otherwise what's wrong with the form. No secret keeps the one the same app had</summary>
    public string? SaveDraft(CompanySetupForm form, string back, string by)
    {
        var id = form.ClientId?.Trim().ToLowerInvariant() ?? "";
        lock (file.Gate)
        {
            var all = file.Read();
            var kept = new[] { all.Draft, all.Live }.FirstOrDefault(setup => setup?.Kind == form.Kind && setup?.ClientId == id)?.Secret;
            if (ProblemIn(form, hasSecret: !string.IsNullOrEmpty(kept)) is { } problem)
            {
                return problem;
            }

            all.Draft = new CompanySetup
            {
                Kind = form.Kind!,
                Tenant = form.Kind == Microsoft ? Guid.Parse(form.Tenant!.Trim()).ToString() : null,
                Domain = form.Kind == Google ? form.Domain!.Trim().ToLowerInvariant() : null,
                ClientId = id,
                Secret = PlainText.Trimmed(form.Secret) is { } secret ? protector.Protect(secret) : kept!,
                Back = back,
                At = clock.GetUtcNow().UtcDateTime,
                By = by,
                Stamp = Ids.New(),
            };
            all.Tried = null;
            file.Save(all);
            return null;
        }
    }

    /// <summary>null when the server's keys are gone</summary>
    public string? SecretOf(CompanySetup setup)
    {
        try
        {
            return protector.Unprotect(setup.Secret);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public void SaveTry(CompanyTry tried)
    {
        lock (file.Gate)
        {
            // it was changed while they were at the company
            var all = file.Read();
            if (all.Draft?.Stamp != tried.Stamp)
            {
                return;
            }

            all.Tried = tried;
            file.Save(all);
        }
    }

    /// <summary>null when this person may turn the draft on, they have to have tried it themselves</summary>
    public string? NotReady(string by)
    {
        var all = file.Read();
        if (all.Draft is not { } draft)
        {
            return "Set it up first.";
        }

        var isTried = all.Tried is { Ok: true } tried
            && tried.Stamp == draft.Stamp
            && string.Equals(tried.By, by, StringComparison.OrdinalIgnoreCase)
            && clock.GetUtcNow().UtcDateTime - tried.At <= TryGoodFor;
        return isTried ? null : "Use Try it first, with your own account. Turn on works for 30 minutes after it signs you in.";
    }

    /// <summary>nobody signs in with it yet, that's set per account. A new secret for the same company keeps who does</summary>
    public CompanySetup TurnOn()
    {
        lock (file.Gate)
        {
            var all = file.Read();
            var draft = all.Draft ?? throw new InvalidOperationException("Nothing is set up.");
            if (all.Live?.Kind != draft.Kind)
            {
                all.People = [];
            }

            all.Live = draft;
            all.Draft = null;
            all.Tried = null;
            file.Save(all);
            return draft;
        }
    }

    /// <summary>everybody is back on their password. The Google links stay, in case it's turned on again. Gives what was on</summary>
    public CompanySetup? TurnOff()
    {
        lock (file.Gate)
        {
            var all = file.Read();
            var was = all.Live;
            all.Live = null;
            all.Draft = null;
            all.Tried = null;
            all.People = [];
            file.Save(all);
            return was;
        }
    }

    /// <summary>this AD account signs in with the company, its password isn't used here</summary>
    public bool Uses(string username)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            return all.Live is not null && all.People.Contains(username.ToLowerInvariant());
        }
    }

    /// <summary>everybody who does, in lower case. Nobody while it's off</summary>
    public IReadOnlySet<string> People()
    {
        lock (file.Gate)
        {
            var all = file.Read();
            return all.Live is null ? new HashSet<string>() : [.. all.People];
        }
    }

    /// <summary>gives the ones it changed</summary>
    public IReadOnlyList<string> Set(IEnumerable<string> usernames, bool company)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            var changed = usernames.Where(username => SetOne(all.People, username.ToLowerInvariant(), company)).ToList();
            file.Save(all);
            return changed;
        }
    }

    /// <summary>null when they never did</summary>
    public DateTime? LastUsed(string username)
    {
        lock (file.Gate)
        {
            return file.Read().Used.TryGetValue(username.ToLowerInvariant(), out var at) ? at : null;
        }
    }

    /// <summary>they just signed in with it</summary>
    public void Used(string username)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            all.Used[username.ToLowerInvariant()] = clock.GetUtcNow().UtcDateTime;
            file.Save(all);
        }
    }

    /// <summary>who this Google account signed in as before, null the first time</summary>
    public string? LinkedTo(string subject)
    {
        lock (file.Gate)
        {
            return file.Read().Links.GetValueOrDefault(subject)?.Username;
        }
    }

    public bool IsLinkedToAnother(string username, string subject)
    {
        lock (file.Gate)
        {
            return file.Read().Links.Any(link =>
                link.Key != subject && string.Equals(link.Value.Username, username, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Link(string subject, string username, string? email)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            all.Links[subject] = new CompanyLink { Username = username, Email = email };
            file.Save(all);
        }
    }

    private static bool SetOne(HashSet<string> people, string username, bool company) =>
        company ? people.Add(username) : people.Remove(username);

    private static string? ProblemIn(CompanySetupForm form, bool hasSecret)
    {
        if (form.Kind is not (Microsoft or Google))
        {
            return "Select Microsoft 365 or Google Workspace.";
        }

        if ((form.Kind == Microsoft ? MicrosoftProblem(form) : GoogleProblem(form)) is { } problem)
        {
            return problem;
        }

        if (string.IsNullOrWhiteSpace(form.Secret) && !hasSecret)
        {
            return "Enter the client secret.";
        }

        return form.Secret?.Length > LongestSecret ? "The client secret is too long." : null;
    }

    private static string? MicrosoftProblem(CompanySetupForm form)
    {
        if (!Guid.TryParse(form.Tenant?.Trim(), out _))
        {
            return "Enter the tenant ID: the Directory (tenant) ID on the app's Overview page in Entra.";
        }

        return Guid.TryParse(form.ClientId?.Trim(), out _)
            ? null
            : "Enter the client ID: the Application (client) ID on the app's Overview page in Entra.";
    }

    private static string? GoogleProblem(CompanySetupForm form)
    {
        if (!DomainShape().IsMatch(form.Domain?.Trim().ToLowerInvariant() ?? ""))
        {
            return "Enter your Workspace domain, such as contoso.com.";
        }

        return GoogleClientShape().IsMatch(form.ClientId?.Trim() ?? "")
            ? null
            : "Enter the client ID, which ends in .apps.googleusercontent.com.";
    }

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$")]
    private static partial Regex DomainShape();

    [GeneratedRegex(@"^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com$")]
    private static partial Regex GoogleClientShape();
}
