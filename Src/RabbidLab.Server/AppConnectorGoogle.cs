using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>Google Workspace over the Admin SDK, signed in as a service account that acts as an admin of the domain</summary>
public sealed class GoogleConnector(AppHttp http, TimeProvider clock) : IAppConnector
{
    private const string Api = "https://admin.googleapis.com/admin/directory/v1";
    private const int PageSize = 200;
    private const int Most = 50_000;
    private const int AtOnce = 5;

    private readonly GoogleSignIn signIn = new(http, clock);

    public string Kind => "google";
    public string Name => "Google Workspace";
    public string About => "Users and groups, through the Admin SDK. Needs a service account key with domain-wide delegation.";
    public string Account => "user";
    public string Group => "group";
    public bool CanCreate => true;

    public IReadOnlyList<ConnectorField> Fields { get; } =
    [
        new("domain", "Domain", "example.com"),
        new("admin", "Act as this admin", "admin@example.com"),
        new("key", "Service account key (JSON)", "Paste the contents of the key file", Secret: true, Long: true),
    ];

    public string? Bad(AppLink link)
    {
        if (link["domain"].Length == 0 || !link["admin"].Contains('@'))
        {
            return "Enter the domain and the email address of an admin to act as.";
        }

        if (AppHttp.Parse(link.Secret ?? "") is not { } key)
        {
            return "The service account key is not JSON. Paste the contents of the key file.";
        }

        var isKey = key.Value("client_email").Length > 0 && key.Value("private_key").Length > 0;
        return isKey ? null : "Paste the service account key: the JSON file from Google Cloud, with client_email and private_key.";
    }

    public async Task<AppSnapshot> Read(AppLink link, CancellationToken stop)
    {
        var domain = Uri.EscapeDataString(link["domain"]);
        var users = await ReadAll(link, $"users?domain={domain}&orderBy=email&", "users", stop);
        var found = await ReadAll(link, $"groups?domain={domain}&", "groups", stop);

        // one call per group, so a few at a time or a big domain takes minutes
        var groups = new AppGroup[found.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stop };
        await Parallel.ForAsync(0, found.Count, options, async (index, token) => groups[index] = await ReadGroup(link, found[index], token));
        return new AppSnapshot([.. users.Select(ToAccount)], [.. groups]);
    }

    public async Task<string> Create(AppLink link, AppPerson who, CancellationToken stop)
    {
        if (who.Email.Length == 0 || !who.Email.EndsWith("@" + link["domain"], StringComparison.OrdinalIgnoreCase))
        {
            throw new AppProblem($"{who.Name} has no email address in {link["domain"]} to make the user with.");
        }

        var user = new JsonObject
        {
            ["primaryEmail"] = who.Email,
            ["name"] = new JsonObject
            {
                ["givenName"] = AppJson.FirstOf(who.First, who.Name),
                ["familyName"] = AppJson.FirstOf(who.Last, who.Name),
            },
            // nobody gets told this one, they set their own over google's account recovery
            ["password"] = Passwords.Make(32),
            ["changePasswordAtNextLogin"] = true,
        };
        var made = await Send(link, HttpMethod.Post, "users", user, stop);
        var id = made.Value("id");
        return id.Length > 0 ? id : throw new AppProblem("Google made the user but did not say its id.");
    }

    public Task AddMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop) =>
        Send(link, HttpMethod.Post, Members(group.Id), new JsonObject { ["id"] = account.Id, ["role"] = "MEMBER" }, stop);

    public Task RemoveMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop) =>
        Send(link, HttpMethod.Delete, $"{Members(group.Id)}/{Uri.EscapeDataString(account.Id)}", null, stop);

    public Task Disable(AppLink link, AppAccount account, CancellationToken stop) =>
        Send(link, HttpMethod.Put, $"users/{Uri.EscapeDataString(account.Id)}", new JsonObject { ["suspended"] = true }, stop);

    private static string Members(string group) => $"groups/{Uri.EscapeDataString(group)}/members";

    private async Task<JsonElement> Send(AppLink link, HttpMethod method, string path, JsonObject? body, CancellationToken stop)
    {
        var token = await signIn.Token(link, stop);
        return await http.Send(AppHttp.Request(method, $"{Api}/{path}", token, body), stop);
    }

    // path ends in ? or &, the page goes after it
    private async Task<List<JsonElement>> ReadAll(AppLink link, string path, string list, CancellationToken stop)
    {
        var all = new List<JsonElement>();
        var next = "";
        do
        {
            var from = next.Length > 0 ? $"&pageToken={Uri.EscapeDataString(next)}" : "";
            var page = await Send(link, HttpMethod.Get, $"{path}maxResults={PageSize}{from}", null, stop);
            all.AddRange(page.Items(list));
            next = page.Value("nextPageToken");
        }
        while (next.Length > 0 && all.Count < Most);

        return all.FindAll(item => item.Value("id").Length > 0);
    }

    private async Task<AppGroup> ReadGroup(AppLink link, JsonElement group, CancellationToken stop)
    {
        var id = group.Value("id");
        var members = await ReadAll(link, $"{Members(id)}?", "members", stop);
        return new AppGroup
        {
            Id = id,
            Name = AppJson.FirstOf(group.Value("email"), group.Value("name"), id),
            // a group can have other groups in it, those are not people
            Members = [.. members.Where(member => member.Value("type") == "USER").Select(member => member.Value("id"))],
        };
    }

    private static AppAccount ToAccount(JsonElement user)
    {
        var email = user.Value("primaryEmail");
        return new AppAccount
        {
            Id = user.Value("id"),
            Email = email,
            Login = email.Split('@')[0],
            Name = AppJson.FirstOf(user.Value("name", "fullName"), email),
            Active = !user.IsTrue("suspended"),
            LastSignIn = LastSignIn(user.Value("lastLoginTime")),
        };
    }

    // google says 1970 for someone who never signed in
    private static DateTime? LastSignIn(string text)
    {
        var isTime = DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var time);
        return isTime && time.Year > 1971 ? time : null;
    }
}
