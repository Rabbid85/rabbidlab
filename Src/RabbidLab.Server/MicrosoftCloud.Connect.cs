using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>connecting with an admin's sign-in in the browser, their tokens are gone when it's done</summary>
public sealed partial class MicrosoftCloud
{
    private const string GraphApp = "00000003-0000-0000-c000-000000000000";
    private const string ExchangeApp = "00000002-0000-0ff1-ce00-000000000000";
    private const int AzureTries = 6;
    private const string NoSubscriptions = "Azure: the account you signed in with has no Azure subscriptions it can give access to.";

    private static readonly TimeSpan AzureWait = TimeSpan.FromSeconds(6);

    /// <summary>gives Microsoft's sign-in page to open and waits for the answer, asking twice gives the same one</summary>
    public CloudConnecting Connect(string by)
    {
        lock (gate)
        {
            if (IsBusy)
            {
                return connecting!;
            }

            var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            var state = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
            var answer = new SignInReturn(state);
            var redirect = $"http://localhost:{answer.Port}";
            var connect = new CloudConnecting
            {
                Url = SignInPage(redirect, state, verifier),
                Expires = UtcNow + SignInTime,
                By = by,
                Of = Steps,
            };
            connecting = connect;
            _ = Task.Run(() => Finish(connect, answer, verifier, redirect));
            return connect;
        }
    }

    /// <summary>only while it waits for the sign-in, one that's setting up carries on</summary>
    public bool Cancel()
    {
        lock (gate)
        {
            if (connecting is not { Finished: false, At: 0, Manual: false } waiting)
            {
                return false;
            }

            waiting.Stop.Cancel();
            connecting = null;
            return true;
        }
    }

    private static string SignInPage(string redirect, string state, string verifier)
    {
        var query = QueryString.Create(new Dictionary<string, string?>
        {
            ["client_id"] = SignInClient,
            ["response_type"] = "code",
            ["response_mode"] = "query",
            ["redirect_uri"] = redirect,
            ["scope"] = $"{GraphScope} offline_access",
            ["state"] = state,
            ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        });
        return $"{AdminSignIn}/authorize{query.ToUriComponent()}";
    }

    // nobody waits for this one, so whatever goes wrong has to end up on the page
    private async Task Finish(CloudConnecting connect, SignInReturn answer, string verifier, string redirect)
    {
        try
        {
            var admin = await TradeCode(connect, answer, verifier, redirect);
            await SetUp(connect, admin.Token, admin.Refresh);
        }
        catch (OperationCanceledException) when (connect.Stop.IsCancellationRequested)
        {
            connect.Fail("Connecting was cancelled.");
        }
        catch (Exception e)
        {
            connect.Fail(e is CloudProblem ? e.Message : $"Connecting did not finish: {e.Message}");
        }
    }

    private async Task<(string Token, string? Refresh)> TradeCode(CloudConnecting connect, SignInReturn answer, string verifier, string redirect)
    {
        string code;
        using (answer)
        {
            code = await answer.Code(SignInTime, connect.Stop.Token);
        }

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = SignInClient,
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["code_verifier"] = verifier,
        };
        var signedIn = await http.SignIn($"{AdminSignIn}/token", form, connect.Stop.Token);
        var token = signedIn.Text("access_token") ?? throw new CloudProblem("Microsoft did not sign you in.");
        return (token, signedIn.Text("refresh_token"));
    }

    private async Task SetUp(CloudConnecting connect, string token, string? refresh)
    {
        connect.Start("Reading your tenant");
        var tenant = await ReadTenant(token);
        if (tenant.Id is null)
        {
            throw new CloudProblem("Could not read the tenant.");
        }

        connect.Finish(tenant.ToString());

        connect.Start("Creating the app registration");
        var app = await MakeApp(connect, token);
        var notes = new List<string>();
        var canReadExchange = await TryGiveRole(connect, token, app, notes);
        var subscriptions = await TryGiveAzureReader(connect, refresh, app, notes);
        var connection = new CloudFile
        {
            Tenant = tenant.Id,
            TenantName = tenant.Name,
            Domain = tenant.Domain,
            Initial = tenant.Initial,
            AppId = app.AppId,
            AppObjectId = app.ObjectId,
            ServicePrincipalId = app.PrincipalId,
            Certificate = Protect(app.Certificate.Pfx),
            Thumbprint = app.Certificate.Thumbprint,
            Connected = UtcNow,
            ConnectedBy = connect.By,
            Exchange = canReadExchange,
            Subscriptions = subscriptions,
            Notes = notes,
            Permissions = [.. GraphPermissions],
            Role = RoleName,
        };
        try
        {
            KeepFor(connect, connection);
        }
        catch (OperationCanceledException)
        {
            await TryDeleteHalfMade(app.ObjectId, token);
            throw;
        }

        connect.Succeed();
    }

    private async Task<NewApp> MakeApp(CloudConnecting connect, string token)
    {
        var graph = await FindService(GraphApp, token);
        var exchange = await FindService(ExchangeApp, token);
        List<Grant> grants =
        [
            .. RolesOf(graph, GraphPermissions),
            .. RolesOf(exchange, ["Exchange.ManageAsApp"]).Take(1),
        ];
        var certificate = CloudCertificate.New(AppName);
        var made = await http.Send(HttpMethod.Post, $"{Graph}/applications", token, Registration(connect.By, grants, certificate));
        var appId = made.Text("appId");
        var objectId = made.Text("id");
        if (appId is null || objectId is null)
        {
            throw new CloudProblem("Microsoft did not create the app registration.");
        }

        try
        {
            var principalId = await MakePrincipal(appId, objectId, token);
            connect.Finish($"App registration {AppName}");

            connect.Start("Granting its permissions");
            await GivePermissions(principalId, grants, token);
            var graphCount = grants.Count(grant => grant.Service.App == GraphApp);
            var andExchange = grants.Count > graphCount ? " and Exchange" : "";
            connect.Finish($"{graphCount} Microsoft Graph permissions{andExchange}");
            return new NewApp(appId, objectId, principalId, certificate);
        }
        catch (CloudProblem e)
        {
            // half an app is no use to anyone
            throw new CloudProblem($"{e.Message} {await TryDeleteHalfMade(objectId, token)}");
        }
    }

    private static JsonObject Registration(string by, List<Grant> grants, CloudCertificate certificate) => new()
    {
        ["displayName"] = AppName,
        ["signInAudience"] = "AzureADMyOrg",
        ["notes"] = $"Made by {Product.Title} on {Environment.MachineName} when {by} connected it. Disconnecting in {Product.Title} deletes it.",
        ["requiredResourceAccess"] = new JsonArray([.. grants.GroupBy(grant => grant.Service.App).Select(ToAccess)]),
        ["keyCredentials"] = new JsonArray(new JsonObject
        {
            ["type"] = "AsymmetricX509Cert",
            ["usage"] = "Verify",
            ["key"] = Convert.ToBase64String(certificate.Public),
            ["displayName"] = AppName,
        }),
    };

    private static JsonNode ToAccess(IGrouping<string, Grant> service) => new JsonObject
    {
        ["resourceAppId"] = service.Key,
        ["resourceAccess"] = new JsonArray([.. service.Select(ToRole)]),
    };

    private static JsonNode ToRole(Grant grant) => new JsonObject { ["id"] = grant.RoleId, ["type"] = "Role" };

    private async Task<string> MakePrincipal(string appId, string objectId, string token)
    {
        var made = await http.Send(HttpMethod.Post, $"{Graph}/servicePrincipals", token, new JsonObject { ["appId"] = appId });
        var principalId = made.Text("id") ?? throw new CloudProblem("Microsoft did not create the app registration.");

        // it owns itself, that's what lets Disconnect delete it and nothing else
        var owner = new JsonObject { ["@odata.id"] = $"{Graph}/directoryObjects/{principalId}" };
        await http.Send(HttpMethod.Post, $"{Graph}/applications/{objectId}/owners/$ref", token, owner);
        return principalId;
    }

    private async Task GivePermissions(string principalId, List<Grant> grants, string token)
    {
        foreach (var grant in grants)
        {
            await http.Send(HttpMethod.Post, $"{Graph}/servicePrincipals/{grant.Service.Id}/appRoleAssignedTo", token, new JsonObject
            {
                ["principalId"] = principalId,
                ["resourceId"] = grant.Service.Id,
                ["appRoleId"] = grant.RoleId,
            });
        }
    }

    private async Task<string> TryDeleteHalfMade(string objectId, string token)
    {
        try
        {
            await http.Send(HttpMethod.Delete, $"{Graph}/applications/{objectId}", token);
            return "The app registration that was started has been deleted again.";
        }
        catch (CloudProblem)
        {
            return $"The app registration {AppName} is still in the tenant: delete it in the Microsoft Entra admin center, under App registrations.";
        }
    }

    private async Task<bool> TryGiveRole(CloudConnecting connect, string token, NewApp app, List<string> notes)
    {
        connect.Start($"Giving it the {RoleName} role");
        try
        {
            await http.Send(HttpMethod.Post, $"{Graph}/roleManagement/directory/roleAssignments", token, new JsonObject
            {
                ["principalId"] = app.PrincipalId,
                ["roleDefinitionId"] = GlobalReader,
                ["directoryScopeId"] = "/",
            });
            connect.Finish($"{RoleName} role");
            return true;
        }
        catch (CloudProblem e)
        {
            notes.Add($"Exchange: the {RoleName} role could not be given ({e.Message}). Exchange pages stay empty until it is.");
            return false;
        }
    }

    private async Task<List<string>> TryGiveAzureReader(CloudConnecting connect, string? refresh, NewApp app, List<string> notes)
    {
        connect.Start("Giving it Reader on your Azure subscriptions");
        var given = new List<string>();
        try
        {
            if (refresh is null || await TokenForAzure(refresh) is not { } token)
            {
                notes.Add(NoSubscriptions);
                connect.Finish("No Azure subscriptions");
                return given;
            }

            var answer = await http.Send(HttpMethod.Get, $"{Arm}/subscriptions?api-version=2022-12-01", token);
            var subscriptions = answer.Items("value").ToList();
            foreach (var subscription in subscriptions)
            {
                if (subscription.Text("subscriptionId") is not { } id)
                {
                    continue;
                }

                if (await TryGiveReader(id, app.PrincipalId, token) is { } problem)
                {
                    notes.Add($"Azure: no access to {subscription.Text("displayName")} ({problem}).");
                    continue;
                }

                given.Add(id);
            }

            if (subscriptions.Count == 0)
            {
                notes.Add(NoSubscriptions);
            }

            connect.Finish(given.Count == 0
                ? "No Azure subscriptions"
                : $"Reader on {PlainText.Count(given.Count, "Azure subscription", "Azure subscriptions")}");
        }
        catch (CloudProblem e)
        {
            notes.Add($"Azure: {e.Message}");
        }

        return given;
    }

    private async Task<string?> TokenForAzure(string refresh)
    {
        var answer = await http.SignIn($"{AdminSignIn}/token", new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = SignInClient,
            ["refresh_token"] = refresh,
            ["scope"] = $"{ArmScope} offline_access",
        });
        return answer.Text("access_token");
    }

    // says what went wrong, null when it worked
    private async Task<string?> TryGiveReader(string subscription, string principalId, string token)
    {
        var access = $"/subscriptions/{subscription}/providers/Microsoft.Authorization";
        var body = new JsonObject
        {
            ["properties"] = new JsonObject
            {
                ["roleDefinitionId"] = $"{access}/roleDefinitions/{AzureReader}",
                ["principalId"] = principalId,
                ["principalType"] = "ServicePrincipal",
            },
        };
        for (var tries = 1; ; tries++)
        {
            try
            {
                await http.Send(HttpMethod.Put, $"{Arm}{access}/roleAssignments/{Guid.NewGuid()}?api-version=2022-04-01", token, body);
                return null;
            }
            catch (CloudProblem e) when (tries < AzureTries && e.Message.Contains("PrincipalNotFound", StringComparison.OrdinalIgnoreCase))
            {
                // a new app takes a moment to reach Azure
                await Task.Delay(AzureWait);
            }
            catch (CloudProblem e)
            {
                return e.Message;
            }
        }
    }

    private async Task<Service> FindService(string appId, string token)
    {
        var answer = await http.Send(HttpMethod.Get, $"{Graph}/servicePrincipals?$filter=appId eq '{appId}'&$select=id,appRoles", token);

        // a tenant without Exchange has no such service
        var found = answer.Items("value").FirstOrDefault();
        return new Service(appId, found.Text("id"), [.. found.Items("appRoles")]);
    }

    private static IEnumerable<Grant> RolesOf(Service service, IReadOnlyList<string> names) =>
        service.Roles
            .Where(role => role.Text("value") is { } name && names.Contains(name))
            .Select(role => role.Text("id"))
            .OfType<string>()
            .Select(id => new Grant(service, id));

    private sealed record Service(string App, string? Id, List<JsonElement> Roles);

    private sealed record Grant(Service Service, string RoleId);

    private sealed record NewApp(string AppId, string ObjectId, string PrincipalId, CloudCertificate Certificate);
}
