using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace RabbidLab.Tests;

public sealed class FakeMicrosoft : HttpMessageHandler
{
    private const string Graph = "https://graph.microsoft.com/v1.0/";
    public const string AdminToken = "admin-access-token-ABC";
    public const string AdminRefresh = "admin-refresh-token-XYZ";
    public const string AppToken = "app-access-token";
    private readonly List<(string Method, string Url, string Body, string? Bearer)> sent = [];

    public string Tenant { get; set; } = "tenant-1";

    public int NotYet { get; set; }

    public bool RefusePermissions { get; set; }

    public Func<string, bool>? IsDown { get; set; }

    public Func<string, Task>? Wait { get; set; }

    public bool HasNoExchange { get; set; }

    public string? Garbage { get; set; }
    public string? Anchor { get; private set; }

    public List<string> Sent(string method, string url)
    {
        lock (sent)
        {
            return [.. sent.Where(s => s.Method == method && s.Url.Contains(url, StringComparison.Ordinal)).Select(s => s.Body)];
        }
    }

    public List<string> SentTo(string method, string url)
    {
        lock (sent)
        {
            return [.. sent.Where(s => s.Method == method && s.Url == url).Select(s => s.Body)];
        }
    }

    public List<string?> Bearers(string url)
    {
        lock (sent)
        {
            return [.. sent.Where(s => s.Url.Contains(url, StringComparison.Ordinal)).Select(s => s.Bearer)];
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var method = request.Method.Method;
        lock (sent)
        {
            sent.Add((method, url, body, request.Headers.Authorization?.Parameter));
        }

        if (request.Headers.TryGetValues("X-AnchorMailbox", out var anchor))
        {
            Anchor = anchor.Single();
        }

        if (Wait is not null)
        {
            await Wait(url);
        }

        if (IsDown?.Invoke(url) == true)
        {
            throw new HttpRequestException("No such host is known.");
        }

        return Answer(method, url, body);
    }

    private static HttpResponseMessage Ok(object json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(json), Encoding.UTF8, "application/json") };

    private HttpResponseMessage Answer(string method, string url, string body) =>
        TokenAnswer(url, body) ?? CompanyAnswer(url) ?? SetupAnswer(method, url) ?? PeopleAnswer(url) ?? Ok(
            new { error = new { code = "NotFound", message = $"The fake has no answer for {method} {url}" } },
            HttpStatusCode.NotFound);

    private HttpResponseMessage? TokenAnswer(string url, string body)
    {
        if (url.EndsWith("/organizations/oauth2/v2.0/token", StringComparison.Ordinal))
        {
            if (body.Contains("grant_type=refresh_token", StringComparison.Ordinal))
            {
                return Ok(new { access_token = "admin-arm-token" });
            }

            // only the code the pretend sign-in gave is taken
            return body.Contains("grant_type=authorization_code", StringComparison.Ordinal)
                && body.Contains("code=good-code", StringComparison.Ordinal)
                && body.Contains("code_verifier=", StringComparison.Ordinal)
                ? Ok(new { access_token = AdminToken, refresh_token = AdminRefresh })
                : Ok(
                    new { error = "invalid_grant", error_description = "AADSTS70008: The code is not one Microsoft gave." },
                    HttpStatusCode.BadRequest);
        }

        if (url.EndsWith($"/{Tenant}/oauth2/v2.0/token", StringComparison.Ordinal))
        {
            if (NotYet > 0)
            {
                NotYet--;
                return Ok(
                    new
                    {
                        error = "unauthorized_client",
                        error_description = "AADSTS700016: Application with identifier 'x' was not found in the directory.",
                    },
                    HttpStatusCode.BadRequest);
            }

            return body.Contains("client_assertion=", StringComparison.Ordinal)
                ? Ok(new { access_token = AppToken, expires_in = 3600 })
                : Ok(new { error = "invalid_client" }, HttpStatusCode.Unauthorized);
        }

        return null;
    }

    private HttpResponseMessage? CompanyAnswer(string url)
    {
        if (url.StartsWith(Graph + "organization", StringComparison.Ordinal))
        {
            return Ok(new
            {
                value = new[]
                {
                    new
                    {
                        id = Tenant,
                        displayName = "Northwind Labs",
                        verifiedDomains = new object[]
                        {
                            new { name = "northwindlabs.com", isDefault = true, isInitial = false },
                            new { name = "northwindlabs.onmicrosoft.com", isDefault = false, isInitial = true },
                        },
                    },
                },
            });
        }

        if (url.StartsWith(Graph + "servicePrincipals?", StringComparison.Ordinal))
        {
            if (HasNoExchange && url.Contains("00000002-0000-0ff1-ce00-000000000000", StringComparison.Ordinal))
            {
                return Ok(new { value = Array.Empty<object>() });
            }

            return url.Contains("00000003-0000-0000-c000-000000000000", StringComparison.Ordinal)
                ? Ok(new
                {
                    value = new[]
                    {
                        new
                        {
                            id = "graph-sp",
                            appRoles = new[]
                            {
                                new { id = "user-r", value = "User.Read.All" },
                                new { id = "group-r", value = "Group.Read.All" },
                                new { id = "user-rw", value = "User.ReadWrite.All" },
                                new { id = "group-rw", value = "Group.ReadWrite.All" },
                                new { id = "dir-rw", value = "Directory.ReadWrite.All" },
                            },
                        },
                    },
                })
                : Ok(new
                {
                    value = new[] { new { id = "exo-sp", appRoles = new[] { new { id = "exo-app", value = "Exchange.ManageAsApp" } } } },
                });
        }

        return null;
    }

    private HttpResponseMessage? SetupAnswer(string method, string url)
    {
        if (method == "POST" && url == Graph + "applications")
        {
            return Ok(new { id = "app-object", appId = "app-id" }, HttpStatusCode.Created);
        }

        if (method == "POST" && url == Graph + "servicePrincipals")
        {
            return Ok(new { id = "app-sp" }, HttpStatusCode.Created);
        }

        if (method == "DELETE" || url.EndsWith("/owners/$ref", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (RefusePermissions && url.Contains("appRoleAssignedTo", StringComparison.Ordinal))
        {
            return Ok(
                new
                {
                    error = new { code = "Authorization_RequestDenied", message = "Insufficient privileges to complete the operation." },
                },
                HttpStatusCode.Forbidden);
        }

        if (url.Contains("appRoleAssignedTo", StringComparison.Ordinal)
            || url.Contains("roleManagement/directory/roleAssignments", StringComparison.Ordinal)
            || url.Contains("Microsoft.Authorization/roleAssignments", StringComparison.Ordinal))
        {
            return Ok(new { id = "assigned" }, HttpStatusCode.Created);
        }

        if (url.StartsWith("https://management.azure.com/subscriptions?", StringComparison.Ordinal))
        {
            return Ok(new { value = new[] { new { subscriptionId = "sub-1", displayName = "Production", state = "Enabled" } } });
        }

        return null;
    }

    private HttpResponseMessage? PeopleAnswer(string url)
    {
        if (url.StartsWith(Graph + "users?", StringComparison.Ordinal))
        {
            if (Garbage is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Garbage) };
            }

            return Ok(
                new
                {
                    value = new object[]
                    {
                        new
                        {
                            id = "u1",
                            displayName = "Avery Brooks",
                            userPrincipalName = "avery@northwindlabs.com",
                            accountEnabled = true,
                            onPremisesSyncEnabled = (bool?) null,
                            assignedLicenses = new object[] { new { }, new { } },
                            userType = "Member",
                        },
                        new
                        {
                            id = "u2",
                            displayName = "Jordan Lee",
                            userPrincipalName = "jordan@northwindlabs.com",
                            accountEnabled = true,
                            onPremisesSyncEnabled = (bool?) true,
                            assignedLicenses = Array.Empty<object>(),
                            userType = "Member",
                        },
                    },
                    odataNextLink = Graph + "users-page-2",
                }.Renamed());
        }

        if (url == Graph + "users-page-2")
        {
            return Ok(new
            {
                value = new[]
                {
                    new
                    {
                        id = "u3",
                        displayName = "Sam Patel",
                        userPrincipalName = "sam@northwindlabs.com",
                        accountEnabled = false,
                        userType = "Member",
                    },
                },
            });
        }

        if (url.Contains($"/adminapi/beta/{Tenant}/InvokeCommand", StringComparison.Ordinal))
        {
            return Ok(new
            {
                value = new[]
                {
                    new
                    {
                        ExternalDirectoryObjectId = "m1",
                        DisplayName = "Info",
                        PrimarySmtpAddress = "info@northwindlabs.com",
                        RecipientTypeDetails = "SharedMailbox",
                        EmailAddresses = new[] { "SMTP:info@northwindlabs.com", "smtp:info2@northwindlabs.com", "X500:/o=ExchangeLabs" },
                    },
                },
            });
        }

        return null;
    }
}

internal static class FakeJson
{
    // Graph's paging link is "@odata.nextLink", which an anonymous object can't be named.
    public static JsonNode Renamed(this object value)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(value)!.AsObject();
        if (node.Remove("odataNextLink", out var next))
        {
            node["@odata.nextLink"] = next;
        }

        return node;
    }
}
