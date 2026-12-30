using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>any app with a SCIM 2.0 endpoint (RFC 7644) and a bearer token</summary>
public sealed class ScimConnector(AppHttp http) : IAppConnector
{
    private const string PatchOp = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string ScimJson = "application/scim+json";
    private const int PageSize = 100;
    private const int Most = 50_000;

    public string Kind => "scim";
    public string Name => "SCIM 2.0";
    public string About => "Any app with a SCIM 2.0 endpoint: users and groups.";
    public string Account => "user";
    public string Group => "group";
    public bool CanCreate => true;

    public IReadOnlyList<ConnectorField> Fields { get; } =
    [
        new("url", "Base URL", "https://app.example.com/scim/v2"),
        new("token", "Bearer token", Secret: true),
    ];

    public string? Bad(AppLink link)
    {
        if (!Uri.TryCreate(link["url"], UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
        {
            return "Enter the SCIM base URL, starting with https://.";
        }

        return string.IsNullOrEmpty(link.Secret) ? "Enter the bearer token." : null;
    }

    public async Task<AppSnapshot> Read(AppLink link, CancellationToken stop)
    {
        var users = await ReadAll(link, "Users", stop);
        var groups = await ReadAll(link, "Groups", stop);
        return new AppSnapshot([.. users.Select(ToAccount)], [.. groups.Select(ToGroup)]);
    }

    public async Task<string> Create(AppLink link, AppPerson who, CancellationToken stop)
    {
        if (who.Email.Length == 0)
        {
            throw new AppProblem($"{who.Name} has no email address in Active Directory to make the account with.");
        }

        var user = new JsonObject
        {
            ["schemas"] = new JsonArray(UserSchema),
            ["userName"] = who.Email,
            ["displayName"] = who.Name,
            ["name"] = new JsonObject { ["givenName"] = who.First, ["familyName"] = who.Last, ["formatted"] = who.Name },
            ["emails"] = new JsonArray(new JsonObject { ["value"] = who.Email, ["primary"] = true, ["type"] = "work" }),
            ["active"] = true,
        };
        var made = await http.Send(AppHttp.Request(HttpMethod.Post, $"{Base(link)}/Users", link.Secret, user, ScimJson), stop);
        var id = made.Value("id");
        return id.Length > 0 ? id : throw new AppProblem("The app made the user but did not say its id.");
    }

    public Task AddMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop)
    {
        var members = new JsonArray(new JsonObject { ["value"] = account.Id });
        return Patch(link, "Groups", group.Id, new JsonObject { ["op"] = "add", ["path"] = "members", ["value"] = members }, stop);
    }

    public Task RemoveMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop)
    {
        var member = $"members[value eq \"{account.Id.Replace("\"", "")}\"]";
        return Patch(link, "Groups", group.Id, new JsonObject { ["op"] = "remove", ["path"] = member }, stop);
    }

    public Task Disable(AppLink link, AppAccount account, CancellationToken stop) =>
        Patch(link, "Users", account.Id, new JsonObject { ["op"] = "replace", ["path"] = "active", ["value"] = false }, stop);

    private static string Base(AppLink link) => link["url"].TrimEnd('/');

    private async Task<List<JsonElement>> ReadAll(AppLink link, string list, CancellationToken stop)
    {
        var all = new List<JsonElement>();
        while (all.Count < Most)
        {
            // scim counts from 1
            var url = $"{Base(link)}/{list}?startIndex={all.Count + 1}&count={PageSize}";
            var page = await http.Send(AppHttp.Request(HttpMethod.Get, url, link.Secret), stop);
            var before = all.Count;
            // some send fewer than we ask for, so the next page starts after what we got
            all.AddRange(page.Items("Resources"));
            if (all.Count == before || all.Count >= page.Number("totalResults").GetValueOrDefault())
            {
                break;
            }
        }

        return all.FindAll(item => item.Value("id").Length > 0);
    }

    private static AppAccount ToAccount(JsonElement user)
    {
        var login = user.Value("userName");
        var emails = user.Items("emails").ToList();
        var email = emails.Find(item => item.IsTrue("primary"));
        if (email.ValueKind == JsonValueKind.Undefined)
        {
            email = emails.FirstOrDefault();
        }

        return new AppAccount
        {
            Id = user.Value("id"),
            Login = login,
            Name = AppJson.FirstOf(user.Value("displayName"), user.Value("name", "formatted"), login),
            Email = email.Value("value"),
            Active = !user.IsFalse("active"),
        };
    }

    private static AppGroup ToGroup(JsonElement group)
    {
        var id = group.Value("id");
        return new AppGroup
        {
            Id = id,
            Name = AppJson.FirstOf(group.Value("displayName"), id),
            Members = [.. group.Items("members").Select(member => member.Value("value")).Where(member => member.Length > 0)],
        };
    }

    private Task Patch(AppLink link, string list, string id, JsonObject operation, CancellationToken stop)
    {
        var body = new JsonObject { ["schemas"] = new JsonArray(PatchOp), ["Operations"] = new JsonArray(operation) };
        return http.Send(AppHttp.Request(HttpMethod.Patch, $"{Base(link)}/{list}/{Uri.EscapeDataString(id)}", link.Secret, body, ScimJson), stop);
    }
}
