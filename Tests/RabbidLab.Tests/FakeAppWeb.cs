using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;

namespace RabbidLab.Tests;

/// <summary>a help desk with SCIM and a Google Workspace, both in memory</summary>
public sealed partial class FakeAppWeb : HttpMessageHandler
{
    public const string Scim = "https://helpdesk.contoso.com/scim/v2";
    private const string Google = "https://admin.googleapis.com/admin/directory/v1";

    private readonly List<string> sent = [];
    private int made;

    public List<JsonObject> Users { get; } = [];

    public List<JsonObject> Groups { get; } = [];

    public List<JsonObject> GoogleUsers { get; } = [];

    public List<JsonObject> GoogleGroups { get; } = [];

    /// <summary>google member ids, by group id</summary>
    public Dictionary<string, List<string>> GoogleMembers { get; } = [];

    /// <summary>the help desk never sends more than this at once</summary>
    public int MostPerPage { get; set; } = 1000;

    /// <summary>answers instead of the apps when it gives something back, it gets the method and the address</summary>
    public Func<string, string, HttpResponseMessage?>? Instead { get; set; }

    /// <summary>every request as one line: method, address and body</summary>
    public List<string> Sent
    {
        get
        {
            lock (sent)
            {
                return [.. sent];
            }
        }
    }

    [GeneratedRegex("members\\[value eq \"(.*)\"\\]")]
    private static partial Regex MemberPath();

    public static JsonObject ScimUser(string id, string login, string name, params string[] emails)
    {
        var user = new JsonObject { ["id"] = id, ["userName"] = login, ["displayName"] = name, ["active"] = true };
        user["emails"] = new JsonArray([.. emails.Select((email, index) => new JsonObject { ["value"] = email, ["primary"] = index == emails.Length - 1 })]);
        return user;
    }

    public static JsonObject ScimGroup(string id, string name, params string[] members) => new()
    {
        ["id"] = id,
        ["displayName"] = name,
        ["members"] = new JsonArray([.. members.Select(member => new JsonObject { ["value"] = member })]),
    };

    public static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var url = request.RequestUri!.ToString();
        var method = request.Method.Method;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (sent)
        {
            // the sign-in is signed with the time in it, so it's never the same twice
            sent.Add($"{method} {url} {(url.EndsWith("/token", StringComparison.Ordinal) ? "" : body)}".Trim());
        }
        if (Instead?.Invoke(method, url) is { } other)
        {
            return other;
        }
        if (url == "https://oauth2.googleapis.com/token")
        {
            return Json("""{"access_token":"google token"}""");
        }
        if (request.Headers.Authorization?.Parameter is not ("scim token" or "google token"))
        {
            return Json("""{"detail":"Wrong token"}""", HttpStatusCode.Unauthorized);
        }
        lock (sent)
        {
            return url.StartsWith(Google, StringComparison.Ordinal)
                ? FromGoogle(method, request.RequestUri!, body)
                : FromScim(method, request.RequestUri!, body);
        }
    }

    private HttpResponseMessage FromScim(string method, Uri url, string body)
    {
        var parts = url.AbsolutePath.Replace("/scim/v2/", "", StringComparison.Ordinal).Split('/');
        var list = parts[0] == "Users" ? Users : Groups;
        if (method == "GET")
        {
            var query = HttpUtility.ParseQueryString(url.Query);
            var page = list.Skip(int.Parse(query["startIndex"]!, null) - 1).Take(Math.Min(int.Parse(query["count"]!, null), MostPerPage));
            return Json(new JsonObject { ["totalResults"] = list.Count, ["Resources"] = Copied(page) }.ToJsonString());
        }
        if (method == "POST")
        {
            var user = JsonNode.Parse(body)!.AsObject();
            user["id"] = $"u{++made + 900}";
            Users.Add(user);
            return Json(user.ToJsonString(), HttpStatusCode.Created);
        }
        if (list.Find(item => (string?) item["id"] == Uri.UnescapeDataString(parts[1])) is not { } found)
        {
            return Json("""{"detail":"No such resource"}""", HttpStatusCode.NotFound);
        }
        Patch(found, JsonNode.Parse(body)!["Operations"]![0]!);
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private static void Patch(JsonObject found, JsonNode operation)
    {
        var path = (string) operation["path"]!;
        if (path == "active")
        {
            found["active"] = operation["value"]!.DeepClone();
            return;
        }
        var members = found["members"]!.AsArray();
        if (path == "members")
        {
            members.Add(operation["value"]![0]!.DeepClone());
            return;
        }
        var id = MemberPath().Match(path).Groups[1].Value;
        members.Remove(members.First(member => (string?) member!["value"] == id));
    }

    private HttpResponseMessage FromGoogle(string method, Uri url, string body)
    {
        var parts = url.AbsolutePath.Replace("/admin/directory/v1/", "", StringComparison.Ordinal).Split('/').Select(Uri.UnescapeDataString).ToArray();
        if (parts is ["users"] && method == "GET")
        {
            return Json(new JsonObject { ["users"] = Copied(GoogleUsers) }.ToJsonString());
        }
        if (parts is ["users"])
        {
            var user = JsonNode.Parse(body)!.AsObject();
            user["id"] = $"g{++made + 900}";
            GoogleUsers.Add(user);
            return Json(user.ToJsonString());
        }
        if (parts is ["users", var who])
        {
            GoogleUsers.First(user => (string?) user["id"] == who)["suspended"] = true;
            return Json("{}");
        }
        if (parts is ["groups"])
        {
            return Json(new JsonObject { ["groups"] = Copied(GoogleGroups) }.ToJsonString());
        }
        var members = GoogleMembers[parts[1]];
        if (method == "POST")
        {
            members.Add((string) JsonNode.Parse(body)!["id"]!);
            return Json("{}");
        }
        if (method == "DELETE")
        {
            members.Remove(parts[3]);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        var listed = members.Select(id => new JsonObject { ["id"] = id, ["type"] = "USER" });
        return Json(new JsonObject { ["members"] = Copied(listed) }.ToJsonString());
    }

    private static JsonArray Copied(IEnumerable<JsonObject> items) => new([.. items.Select(item => item.DeepClone())]);
}
