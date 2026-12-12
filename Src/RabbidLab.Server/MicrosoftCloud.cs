using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>The connection to a Microsoft 365 tenant, as kept in cloud.json. The certificate's private key is encrypted.</summary>
public sealed class CloudFile
{
    public string? Tenant { get; set; }
    public string? TenantName { get; set; }
    public string? Domain { get; set; }

    /// <summary>The tenant's onmicrosoft.com domain, which Exchange Online's REST calls are anchored to.</summary>
    public string? Initial { get; set; }

    /// <summary>Rabbid Lab's own app registration in the tenant: its client id, its object id, and its enterprise app's id. An app made by hand has only the client id.</summary>
    public string? AppId { get; set; }
    public string? AppObjectId { get; set; }
    public string? ServicePrincipalId { get; set; }

    /// <summary>The app's certificate as a PFX, encrypted with this server's data protection keys, and its thumbprint.</summary>
    public string? Certificate { get; set; }
    public string? Thumbprint { get; set; }
    public DateTime? Connected { get; set; }
    public string? ConnectedBy { get; set; }
    public bool Exchange { get; set; }
    public List<string> Subscriptions { get; set; } = [];

    /// <summary>What connecting couldn't do, in words, such as Azure without a subscription to give access to.</summary>
    public List<string> Notes { get; set; } = [];

    /// <summary>The Microsoft Graph permissions the app has. Empty in a file that never recorded them: that app has FirstPermissions.</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>The directory role the app reads Exchange with.</summary>
    public string? Role { get; set; }

    /// <summary>True when someone made the app registration themselves, with the script.</summary>
    public bool Manual { get; set; }

    /// <summary>The certificate the manual setup's script carries, as an encrypted PFX, until its app is connected.</summary>
    public string? Pending { get; set; }
}

/// <summary>Connecting under way: the sign-in at Microsoft (or an app made by hand being checked), then each step as it's done.</summary>
public sealed class CloudConnecting
{
    /// <summary>Microsoft's sign-in page for this connect. Empty when an app made by hand is being checked: nobody signs in here.</summary>
    public string Url { get; init; } = "";
    public DateTime Expires { get; init; }
    public string By { get; init; } = "";
    public bool Manual { get; init; }

    /// <summary>How many steps this connect has, for "Step 2 of 5".</summary>
    public int Of { get; init; }
    public string Step { get; set; } = "Waiting for you to sign in at Microsoft";

    /// <summary>Which step it is on, from 1. 0 while it waits for the sign-in.</summary>
    public int At { get; set; }
    public List<string> Done { get; } = [];
    public string? Problem { get; set; }
    public bool Finished { get; set; }
    internal CancellationTokenSource Stop { get; } = new();
}

/// <summary>The HttpClient Microsoft is called with; tests put their own handler in.</summary>
public sealed class CloudHttp(HttpMessageHandler? handler = null)
{
    public HttpClient Client { get; } = handler is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(60) } : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
}

public sealed class CloudProblem(string message) : Exception(message);

/// <summary>Microsoft 365, Entra ID, Exchange and Azure through Rabbid Lab's own app registration, read only. An administrator signs in once in the browser to create it (never stored), or makes it with the script; after that Rabbid Lab authenticates as the app with a certificate.</summary>
public sealed class MicrosoftCloud(DataFolder folder, IDataProtectionProvider protection, CloudHttp http, TimeProvider clock)
{
    // Azure CLI's public client: Microsoft's own, in every tenant, so one sign-in gives tokens for Graph and for Azure. Its redirect address is http://localhost on any port.
    public const string SignInClient = "04b07795-8ddb-461a-bbee-02f9e1bf7b46";
    private const string Login = "https://login.microsoftonline.com";
    private const string Graph = "https://graph.microsoft.com/v1.0";
    private const string GraphApp = "00000003-0000-0000-c000-000000000000";
    private const string ExchangeApp = "00000002-0000-0ff1-ce00-000000000000";
    private const string Arm = "https://management.azure.com";
    public const string GlobalReader = "f2ef992c-3afb-46b9-b7cf-a126ee74c451";
    public const string AzureReader = "acdd72a7-3385-48ef-bd42-f606fba81ae7";

    /// <summary>The directory role the app gets: it reads everything and changes nothing, and Exchange Online takes it from an app.</summary>
    public const string RoleName = "Global Reader";

    /// <summary>Graph application permissions the app gets: what the pages read, and the right to change or delete only itself. Nothing that changes the tenant.</summary>
    public static readonly IReadOnlyList<string> GraphPermissions =
        ["User.Read.All", "Group.Read.All", "Device.Read.All", "Organization.Read.All", "RoleManagement.Read.Directory", "Application.ReadWrite.OwnedBy"];

    /// <summary>What an app has when its file doesn't say: the first set, which came with the Exchange Administrator role.</summary>
    public static readonly IReadOnlyList<string> FirstPermissions =
    [
        "User.ReadWrite.All", "User-PasswordProfile.ReadWrite.All", "User.RevokeSessions.All", "LicenseAssignment.ReadWrite.All", "Group.ReadWrite.All",
        "Device.ReadWrite.All", "Organization.Read.All", "Reports.Read.All", "AuditLog.Read.All", "Policy.Read.All", "RoleManagement.Read.Directory",
        "IdentityRiskyUser.Read.All", "Application.Read.All", "Application.ReadWrite.OwnedBy",
    ];

    /// <summary>How many steps SetUp has, and how many checking an app made by hand has.</summary>
    public const int Steps = 5;
    public const int ManualSteps = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<CloudFile> file = folder.Json<CloudFile>("cloud.json", Json);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.MicrosoftCloud");
    private readonly Lock gate = new();
    private readonly Dictionary<string, (string Token, DateTime Until)> tokens = [];
    private CloudConnecting? connecting;
    private X509Certificate2? certificate;

    /// <summary>How long Microsoft's sign-in may take before a connect gives up.</summary>
    public TimeSpan SignInTime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>How long to wait before asking Microsoft again for a new app's first token, and how many times. Tests shorten it.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(10);
    public int SettleTries { get; set; } = 9;

    public static string AppName => $"{Product.Title} ({Environment.MachineName})";

    public CloudFile Now()
    {
        lock (gate)
        {
            return file.Read();
        }
    }

    public bool Connected => Now() is { AppId: not null, Tenant: not null, Certificate: not null };

    /// <summary>The Graph permissions a connected app has, and the role it reads Exchange with.</summary>
    public static IReadOnlyList<string> Granted(CloudFile f) => f.Permissions.Count > 0 ? f.Permissions : FirstPermissions;

    public static string RoleOf(CloudFile f) => f.Role ?? "Exchange Administrator";

    public CloudConnecting? Connecting
    {
        get
        {
            lock (gate)
            {
                return connecting;
            }
        }
    }

    private bool Busy => connecting is { Finished: false } busy && busy.Expires > clock.GetUtcNow().UtcDateTime;

    /// <summary>The connect that is under way and still has time, if any.</summary>
    public CloudConnecting? Active
    {
        get
        {
            lock (gate)
            {
                return Busy ? connecting : null;
            }
        }
    }

    // --- Connecting ---

    /// <summary>Starts a connect: a one-time listener on this computer for Microsoft's answer, and the address of Microsoft's sign-in page for the browser to open (authorization code with PKCE). While one waits, it is given again.</summary>
    public CloudConnecting Connect(string by)
    {
        lock (gate)
        {
            if (Busy)
            {
                return connecting!;
            }
            var verifier = Url64(RandomNumberGenerator.GetBytes(32));
            var state = Url64(RandomNumberGenerator.GetBytes(24));
            var back = new SignInReturn(state);
            var redirect = $"http://localhost:{back.Port}";
            var query = QueryString.Create(new Dictionary<string, string?>
            {
                ["client_id"] = SignInClient, ["response_type"] = "code", ["response_mode"] = "query", ["redirect_uri"] = redirect,
                ["scope"] = "https://graph.microsoft.com/.default offline_access", ["state"] = state,
                ["code_challenge"] = Url64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256", ["prompt"] = "select_account",
            });
            var c = new CloudConnecting { Url = $"{Login}/organizations/oauth2/v2.0/authorize{query.ToUriComponent()}", Expires = clock.GetUtcNow().UtcDateTime + SignInTime, By = by, Of = Steps };
            connecting = c;
            _ = Task.Run(() => Finish(c, back, verifier, redirect));
            return c;
        }
    }

    /// <summary>Stops a connect that still waits for the sign-in. One that is setting up carries on.</summary>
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

    // Waits for the browser to come back with the code, trades it for the admin's token, then sets the tenant up. Every problem lands on the connecting card.
    private async Task Finish(CloudConnecting c, SignInReturn back, string verifier, string redirect)
    {
        try
        {
            string code;
            using (back)
            {
                code = await back.Code(SignInTime, c.Stop.Token);
            }
            var signedIn = await Post($"{Login}/organizations/oauth2/v2.0/token", new()
            {
                ["grant_type"] = "authorization_code", ["client_id"] = SignInClient, ["code"] = code, ["redirect_uri"] = redirect, ["code_verifier"] = verifier,
            }, c.Stop.Token);
            await SetUp(c, Text(signedIn, "access_token") ?? throw new CloudProblem("Microsoft did not sign you in."), Text(signedIn, "refresh_token"));
        }
        catch (OperationCanceledException) when (c.Stop.IsCancellationRequested)
        {
            c.Problem = "Connecting was cancelled.";
            c.Finished = true;
        }
        catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException or JsonException)
        {
            c.Problem = e is CloudProblem ? e.Message : $"Could not reach Microsoft: {e.Message}";
            c.Finished = true;
        }
    }

    // Tenant, app registration and certificate, consent, the reading role, then Azure. The admin's tokens don't outlive this method.
    private async Task SetUp(CloudConnecting c, string token, string? refresh)
    {
        Step(c, "Reading your tenant");
        var org = (await Call(HttpMethod.Get, $"{Graph}/organization?$select=id,displayName,verifiedDomains", token))?["value"]?[0];
        var tenant = Text(org, "id") ?? throw new CloudProblem("Could not read the tenant.");
        var (domain, initial) = Domains(org);
        Done(c, $"Tenant {Text(org, "displayName")} ({domain})");

        Step(c, "Creating the app registration");
        var graphSp = await ServicePrincipal(GraphApp, token);
        var exchangeSp = await ServicePrincipal(ExchangeApp, token);
        var roles = graphSp?["appRoles"]?.AsArray().Where(r => GraphPermissions.Contains(Text(r, "value"))).Select(r => Text(r, "id")!).ToList() ?? [];
        var manageAsApp = exchangeSp?["appRoles"]?.AsArray().FirstOrDefault(r => Text(r, "value") == "Exchange.ManageAsApp") is { } m ? Text(m, "id") : null;
        var name = AppName;
        var made = NewCertificate(name);
        var access = new JsonArray { new JsonObject { ["resourceAppId"] = GraphApp, ["resourceAccess"] = new JsonArray([.. roles.Select(id => (JsonNode) new JsonObject { ["id"] = id, ["type"] = "Role" })]) } };
        if (manageAsApp is not null)
        {
            access.Add(new JsonObject { ["resourceAppId"] = ExchangeApp, ["resourceAccess"] = new JsonArray(new JsonObject { ["id"] = manageAsApp, ["type"] = "Role" }) });
        }
        var app = await Call(HttpMethod.Post, $"{Graph}/applications", token, new JsonObject
        {
            ["displayName"] = name,
            ["signInAudience"] = "AzureADMyOrg",
            ["notes"] = $"Made by {Product.Title} on {Environment.MachineName} when {c.By} connected it. Disconnecting in {Product.Title} deletes it.",
            ["requiredResourceAccess"] = access,
            ["keyCredentials"] = new JsonArray(new JsonObject { ["type"] = "AsymmetricX509Cert", ["usage"] = "Verify", ["key"] = Convert.ToBase64String(made.Public), ["displayName"] = name }),
        });
        var appId = Text(app, "appId") ?? throw new CloudProblem("Microsoft did not create the app registration.");
        var appObject = Text(app, "id")!;
        string spId;
        try
        {
            var sp = await Call(HttpMethod.Post, $"{Graph}/servicePrincipals", token, new JsonObject { ["appId"] = appId });
            spId = Text(sp, "id")!;
            // It owns itself, so Application.ReadWrite.OwnedBy lets Disconnect delete it and nothing else.
            await Call(HttpMethod.Post, $"{Graph}/applications/{appObject}/owners/$ref", token, new JsonObject { ["@odata.id"] = $"{Graph}/directoryObjects/{spId}" });
            Done(c, $"App registration {name}");

            Step(c, "Granting its permissions");
            foreach (var role in roles)
            {
                await Call(HttpMethod.Post, $"{Graph}/servicePrincipals/{Text(graphSp, "id")}/appRoleAssignedTo", token,
                    new JsonObject { ["principalId"] = spId, ["resourceId"] = Text(graphSp, "id"), ["appRoleId"] = role });
            }
            if (manageAsApp is not null)
            {
                await Call(HttpMethod.Post, $"{Graph}/servicePrincipals/{Text(exchangeSp, "id")}/appRoleAssignedTo", token,
                    new JsonObject { ["principalId"] = spId, ["resourceId"] = Text(exchangeSp, "id"), ["appRoleId"] = manageAsApp });
            }
            Done(c, $"{roles.Count} Microsoft Graph permissions{(manageAsApp is null ? "" : " and Exchange")}");
        }
        catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException)
        {
            // An app registration without its permissions is of no use to anyone: it goes again.
            var gone = true;
            try
            {
                await Call(HttpMethod.Delete, $"{Graph}/applications/{appObject}", token);
            }
            catch (Exception x) when (x is CloudProblem or HttpRequestException or TaskCanceledException)
            {
                gone = false;
            }
            throw new CloudProblem($"{(e is CloudProblem ? e.Message : $"Could not reach Microsoft: {e.Message}")} "
                + (gone ? "The app registration that was started has been deleted again." : $"The app registration {name} is still in the tenant: delete it in the Microsoft Entra admin center, under App registrations."));
        }

        var notes = new List<string>();
        Step(c, $"Giving it the {RoleName} role");
        var exchange = false;
        try
        {
            await Call(HttpMethod.Post, $"{Graph}/roleManagement/directory/roleAssignments", token,
                new JsonObject { ["principalId"] = spId, ["roleDefinitionId"] = GlobalReader, ["directoryScopeId"] = "/" });
            exchange = true;
            Done(c, $"{RoleName} role");
        }
        catch (CloudProblem e)
        {
            notes.Add($"Exchange: the {RoleName} role could not be given ({e.Message}). Exchange pages stay empty until it is.");
        }

        var subscriptions = new List<string>();
        Step(c, "Giving it Reader on your Azure subscriptions");
        try
        {
            var arm = refresh is null ? null : await Refresh(refresh, $"{Arm}/.default offline_access");
            var subs = arm is null ? [] : (await Call(HttpMethod.Get, $"{Arm}/subscriptions?api-version=2022-12-01", arm))?["value"]?.AsArray() ?? [];
            foreach (var s in subs)
            {
                var id = Text(s, "subscriptionId")!;
                // A new enterprise app takes a moment to reach Azure: tried a few times.
                for (var tries = 0; ; tries++)
                {
                    try
                    {
                        await Call(HttpMethod.Put, $"{Arm}/subscriptions/{id}/providers/Microsoft.Authorization/roleAssignments/{Guid.NewGuid()}?api-version=2022-04-01", arm!, new JsonObject
                        {
                            ["properties"] = new JsonObject
                            {
                                ["roleDefinitionId"] = $"/subscriptions/{id}/providers/Microsoft.Authorization/roleDefinitions/{AzureReader}",
                                ["principalId"] = spId,
                                ["principalType"] = "ServicePrincipal",
                            },
                        });
                        subscriptions.Add(id);
                        break;
                    }
                    catch (CloudProblem e) when (tries < 5 && e.Message.Contains("PrincipalNotFound", StringComparison.OrdinalIgnoreCase))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(6));
                    }
                    catch (CloudProblem e)
                    {
                        notes.Add($"Azure: no access to {Text(s, "displayName")} ({e.Message}).");
                        break;
                    }
                }
            }
            if (subs.Count == 0)
            {
                notes.Add("Azure: the account you signed in with has no Azure subscriptions it can give access to.");
            }
            Done(c, subscriptions.Count == 0 ? "No Azure subscriptions" : $"Reader on {subscriptions.Count} Azure subscription{(subscriptions.Count == 1 ? "" : "s")}");
        }
        catch (CloudProblem e)
        {
            notes.Add($"Azure: {e.Message}");
        }

        lock (gate)
        {
            file.Save(new CloudFile
            {
                Tenant = tenant, TenantName = Text(org, "displayName"), Domain = domain, Initial = initial, AppId = appId, AppObjectId = appObject, ServicePrincipalId = spId,
                Certificate = Convert.ToBase64String(protector.Protect(made.Pfx)), Thumbprint = made.Thumbprint,
                Connected = clock.GetUtcNow().UtcDateTime, ConnectedBy = c.By, Exchange = exchange, Subscriptions = subscriptions, Notes = notes,
                Permissions = [.. GraphPermissions], Role = RoleName,
            });
            certificate = null;
            tokens.Clear();
        }
        c.Step = "Connected";
        c.Finished = true;
    }

    // --- Set up by hand: the script makes the app, and the two IDs it prints connect it ---

    /// <summary>The script that makes the app registration by hand. It carries the public half of a certificate made here; the private half waits in cloud.json, encrypted, for the app to be connected.</summary>
    public string Script()
    {
        lock (gate)
        {
            var f = file.Read();
            byte[] cert;
            if (f.Pending is { } kept)
            {
                using var have = X509CertificateLoader.LoadPkcs12(protector.Unprotect(Convert.FromBase64String(kept)), null);
                cert = have.RawData;
            }
            else
            {
                var made = NewCertificate(AppName);
                f.Pending = Convert.ToBase64String(protector.Protect(made.Pfx));
                file.Save(f);
                cert = made.Public;
            }
            return CloudScript.Text(AppName, Convert.ToBase64String(cert));
        }
    }

    /// <summary>Checks an app registration made with the script, by signing in as it with the certificate the script carried, and connects it.</summary>
    public CloudConnecting ConnectManual(string by, string tenant, string appId)
    {
        lock (gate)
        {
            if (Busy)
            {
                throw new CloudProblem("Microsoft cloud is being connected already. Wait for that to finish, or cancel it.");
            }
            var pending = file.Read().Pending ?? throw new CloudProblem("Open Set up manually and run its script first: the script carries the certificate the app signs in with.");
            var c = new CloudConnecting { By = by, Manual = true, Of = ManualSteps, Expires = clock.GetUtcNow().UtcDateTime.AddMinutes(10), Step = "Signing in as the app" };
            connecting = c;
            _ = Task.Run(() => Check(c, tenant, appId, pending));
            return c;
        }
    }

    // Signs in as the app, reads the tenant, connects, then sees what Exchange and Azure let it read. No administrator's token is ever here.
    private async Task Check(CloudConnecting c, string tenant, string appId, string pending)
    {
        try
        {
            Step(c, "Signing in as the app");
            using var cert = X509CertificateLoader.LoadPkcs12(protector.Unprotect(Convert.FromBase64String(pending)), null);
            var audience = $"{Login}/{tenant}/oauth2/v2.0/token";
            string? token = null;
            // A new app takes a minute or so to reach every sign-in server: asked again a few times.
            for (var tries = 0; token is null; tries++)
            {
                try
                {
                    token = Text(await Post(audience, new()
                    {
                        ["grant_type"] = "client_credentials", ["client_id"] = appId, ["scope"] = "https://graph.microsoft.com/.default",
                        ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer", ["client_assertion"] = Assertion(cert, appId, audience),
                    }, CancellationToken.None), "access_token") ?? throw new CloudProblem("Microsoft did not give the app a token.");
                }
                catch (CloudProblem e) when (e.Message == NotYet && tries < SettleTries)
                {
                    await Task.Delay(Settle);
                }
                catch (CloudProblem e) when (e.Message == NotYet)
                {
                    throw new CloudProblem("Microsoft does not know that app with this server's certificate. Check the two IDs, and that the script you ran was copied from this window.");
                }
            }
            Done(c, "Signed in as the app");

            Step(c, "Reading your tenant");
            var org = (await Call(HttpMethod.Get, $"{Graph}/organization?$select=id,displayName,verifiedDomains", token))?["value"]?[0];
            if (!string.Equals(Text(org, "id"), tenant, StringComparison.OrdinalIgnoreCase))
            {
                throw new CloudProblem("Could not read the tenant as the app. It needs the Organization.Read.All permission, with admin consent.");
            }
            var (domain, initial) = Domains(org);
            Done(c, $"Tenant {Text(org, "displayName")} ({domain})");
            var saved = new CloudFile
            {
                Tenant = Text(org, "id"), TenantName = Text(org, "displayName"), Domain = domain, Initial = initial, AppId = appId,
                Certificate = pending, Thumbprint = cert.Thumbprint, Connected = clock.GetUtcNow().UtcDateTime, ConnectedBy = c.By, Manual = true,
                Permissions = [.. Roles(token) ?? GraphPermissions], Role = RoleName,
            };
            lock (gate)
            {
                file.Save(saved);
                certificate = null;
                tokens.Clear();
            }

            Step(c, "Checking Exchange and Azure");
            try
            {
                await Exchange("Get-AcceptedDomain", most: 1);
                saved.Exchange = true;
                Done(c, "Exchange");
            }
            catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException or JsonException)
            {
                saved.Notes.Add($"Exchange: the app could not read it ({(e is CloudProblem ? e.Message : "no answer")}). It needs Exchange.ManageAsApp and the {RoleName} role.");
            }
            try
            {
                saved.Subscriptions = [.. (await AzureList("subscriptions?api-version=2022-12-01")).Select(s => Text(s, "subscriptionId")).OfType<string>()];
                if (saved.Subscriptions.Count == 0)
                {
                    saved.Notes.Add("Azure: the app has no subscriptions. Give it the Reader role on a subscription in the Azure portal, under Access control (IAM).");
                }
            }
            catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException or JsonException)
            {
                saved.Notes.Add($"Azure: {(e is CloudProblem ? e.Message : "no answer")}");
            }
            lock (gate)
            {
                file.Save(saved);
            }
            c.Step = "Connected";
            c.Finished = true;
        }
        catch (Exception e) when (e is CloudProblem or HttpRequestException or TaskCanceledException or JsonException or CryptographicException)
        {
            c.Problem = e is CloudProblem ? e.Message
                : e is CryptographicException ? "This server can no longer read the certificate it made. Open Set up manually again for a new script." : $"Could not reach Microsoft: {e.Message}";
            c.Finished = true;
        }
    }

    // The application permissions a token says the app has. Null when the token cannot be read.
    private static List<string>? Roles(string token)
    {
        try
        {
            var body = token.Split('.') is { Length: 3 } parts ? parts[1].Replace('-', '+').Replace('_', '/') : null;
            return body is null ? null
                : JsonNode.Parse(Convert.FromBase64String(body + new string('=', (4 - body.Length % 4) % 4)))?["roles"]?.AsArray().Select(r => r?.GetValue<string>()).OfType<string>().ToList();
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // A certificate for the app to sign in with, good for two years: its PFX with the private key, and the public half Microsoft is given.
    private static (byte[] Pfx, byte[] Public, string Thumbprint) NewCertificate(string name)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        return (made.Export(X509ContentType.Pfx), made.RawData, made.Thumbprint);
    }

    private static (string? Domain, string? Initial) Domains(JsonNode? org) =>
        (org?["verifiedDomains"]?.AsArray().FirstOrDefault(d => d?["isDefault"]?.GetValue<bool>() == true)?["name"]?.GetValue<string>(),
            org?["verifiedDomains"]?.AsArray().FirstOrDefault(d => d?["isInitial"]?.GetValue<bool>() == true)?["name"]?.GetValue<string>());

    private static string Url64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static void Step(CloudConnecting c, string step)
    {
        c.Step = step;
        c.At++;
    }

    private static void Done(CloudConnecting c, string done)
    {
        lock (c.Done)
        {
            c.Done.Add(done);
        }
    }

    private async Task<JsonNode?> ServicePrincipal(string appId, string token) =>
        (await Call(HttpMethod.Get, $"{Graph}/servicePrincipals?$filter=appId eq '{appId}'&$select=id,appRoles", token))?["value"]?[0];

    private async Task<string?> Refresh(string refresh, string scope)
    {
        var answer = await Post($"{Login}/organizations/oauth2/v2.0/token", new()
        {
            ["grant_type"] = "refresh_token", ["client_id"] = SignInClient, ["refresh_token"] = refresh, ["scope"] = scope,
        }, CancellationToken.None);
        return Text(answer, "access_token");
    }

    /// <summary>Forgets the connection and deletes the app registration in the tenant, with its permissions and role.</summary>
    public async Task<string?> Disconnect()
    {
        string? problem = null;
        var f = Now();
        if (f.AppId is not null && f.Tenant is not null)
        {
            try
            {
                await Call(HttpMethod.Delete, f.AppObjectId is { } id ? $"{Graph}/applications/{id}" : $"{Graph}/applications(appId='{f.AppId}')", await Token("https://graph.microsoft.com/.default"));
            }
            catch (CloudProblem e)
            {
                problem = $"The app registration {f.AppId} could not be deleted ({e.Message}). Delete it in the Microsoft Entra admin center, under App registrations.";
            }
        }
        lock (gate)
        {
            connecting?.Stop.Cancel();
            file.Save(new CloudFile());
            certificate = null;
            tokens.Clear();
            connecting = null;
        }
        return problem;
    }

    // --- Authenticating as the app and calling Microsoft ---

    // What Microsoft's sign-in says of an app, or its certificate, that it does not know (yet).
    private const string NotYet = "Microsoft is still setting up Rabbid Lab's app. Try again in a minute.";

    /// <summary>An app token (client credentials with a certificate assertion), cached until 5 minutes before expiry.</summary>
    public async Task<string> Token(string scope)
    {
        X509Certificate2 cert;
        CloudFile f;
        lock (gate)
        {
            f = file.Read();
            if (f.Tenant is null || f.AppId is null || f.Certificate is null)
            {
                throw new CloudProblem("Microsoft cloud is not connected.");
            }
            if (tokens.TryGetValue(scope, out var kept) && kept.Until > clock.GetUtcNow().UtcDateTime)
            {
                return kept.Token;
            }
            cert = certificate ??= X509CertificateLoader.LoadPkcs12(protector.Unprotect(Convert.FromBase64String(f.Certificate)), null);
        }
        var audience = $"{Login}/{f.Tenant}/oauth2/v2.0/token";
        var answer = await Post(audience, new()
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = f.AppId,
            ["scope"] = scope,
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = Assertion(cert, f.AppId, audience),
        }, CancellationToken.None);
        var token = Text(answer, "access_token") ?? throw new CloudProblem("Microsoft did not give the app a token.");
        lock (gate)
        {
            tokens[scope] = (token, clock.GetUtcNow().UtcDateTime.AddSeconds((answer?["expires_in"]?.GetValue<int>() ?? 3600) - 300));
        }
        return token;
    }

    // The signed statement the app signs in with: who it is, for which token endpoint, for the next ten minutes.
    public string Assertion(X509Certificate2 cert, string appId, string audience)
    {
        static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var head = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["alg"] = "RS256", ["typ"] = "JWT", ["x5t"] = B64(cert.GetCertHash()) }));
        var body = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = audience, ["iss"] = appId, ["sub"] = appId, ["jti"] = Guid.NewGuid().ToString(), ["nbf"] = now - 60, ["exp"] = now + 600,
        }));
        using var key = cert.GetRSAPrivateKey() ?? throw new CloudProblem("The app's certificate has no private key.");
        var sig = key.SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{head}.{body}.{B64(sig)}";
    }

    /// <summary>Every item of a Graph list, page by page, up to a limit.</summary>
    public async Task<List<JsonNode>> GraphList(string path, int most = 5000)
    {
        var token = await Token("https://graph.microsoft.com/.default");
        var all = new List<JsonNode>();
        for (string? next = $"{Graph}/{path}"; next is not null && all.Count < most;)
        {
            var page = await Call(HttpMethod.Get, next, token);
            all.AddRange(page?["value"]?.AsArray().OfType<JsonNode>() ?? []);
            next = Text(page, "@odata.nextLink");
        }
        return all;
    }

    /// <summary>A person's Microsoft 365 picture, the one Teams and Outlook show, 96 pixels square: by their sign-in name, or by their mail nickname when that name is not theirs in Microsoft 365. Null when they have none.</summary>
    public async Task<byte[]?> Photo(string name, string nickname)
    {
        var token = await Token("https://graph.microsoft.com/.default");
        async Task<byte[]?> Of(string user)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Graph}/users/{Uri.EscapeDataString(user)}/photos/96x96/$value");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.Client.SendAsync(request);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
        }
        if (await Of(name) is { } mine)
        {
            return mine;
        }
        var found = await GraphList($"users?$filter=mailNickname eq '{nickname.Replace("'", "''")}'&$select=id", 1);
        return found.Count == 1 && Text(found[0], "id") is { } id ? await Of(id) : null;
    }

    /// <summary>An Exchange Online cmdlet through its REST endpoint, as the Exchange module runs it with an app's token.</summary>
    public async Task<List<JsonNode>> Exchange(string cmdlet, JsonObject? parameters = null, int most = 5000)
    {
        var f = Now();
        var token = await Token("https://outlook.office365.com/.default");
        var all = new List<JsonNode>();
        string? next = $"https://outlook.office365.com/adminapi/beta/{f.Tenant}/InvokeCommand";
        var body = new JsonObject { ["CmdletInput"] = new JsonObject { ["CmdletName"] = cmdlet, ["Parameters"] = parameters ?? new JsonObject() } };
        while (next is not null && all.Count < most)
        {
            var page = await Call(HttpMethod.Post, next, token, (JsonNode) body.DeepClone(), anchor: $"UPN:SystemMailbox{{bb558c35-97f1-4cb9-8ff7-d53741dc928c}}@{f.Initial ?? f.Domain}");
            all.AddRange(page?["value"]?.AsArray().OfType<JsonNode>() ?? []);
            next = Text(page, "@odata.nextLink");
        }
        return all;
    }

    /// <summary>An Azure Resource Manager list, page by page.</summary>
    public async Task<List<JsonNode>> AzureList(string path)
    {
        var token = await Token($"{Arm}/.default");
        var all = new List<JsonNode>();
        for (string? next = $"{Arm}/{path}"; next is not null && all.Count < 5000;)
        {
            var page = await Call(HttpMethod.Get, next, token);
            all.AddRange(page?["value"]?.AsArray().OfType<JsonNode>() ?? []);
            next = Text(page, "nextLink");
        }
        return all;
    }

    private async Task<JsonNode?> Call(HttpMethod method, string url, string token, JsonNode? body = null, string? anchor = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (anchor is not null)
        {
            request.Headers.TryAddWithoutValidation("X-AnchorMailbox", anchor);
        }
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }
        using var response = await http.Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new CloudProblem(Said(response.StatusCode, text));
        }
        return text.Length == 0 ? null : JsonNode.Parse(text);
    }

    private async Task<JsonNode?> Post(string url, Dictionary<string, string> form, CancellationToken stop)
    {
        using var response = await http.Client.PostAsync(url, new FormUrlEncodedContent(form), stop);
        var text = await response.Content.ReadAsStringAsync(stop);
        if (!response.IsSuccessStatusCode)
        {
            var j = text.StartsWith('{') ? JsonNode.Parse(text) : null;
            var said = Text(j, "error_description")?.Split('\r', '\n')[0] ?? Text(j, "error") ?? $"HTTP {(int) response.StatusCode}";
            // A new app's certificate takes a minute or so to reach every sign-in server.
            throw new CloudProblem(said.Contains("AADSTS700016") || said.Contains("AADSTS7000215") || said.Contains("AADSTS700027") ? NotYet : said);
        }
        return JsonNode.Parse(text);
    }

    // Microsoft's error in a line: its message when it sent one.
    private static string Said(HttpStatusCode code, string text)
    {
        try
        {
            var j = JsonNode.Parse(text);
            var e = j?["error"];
            var message = e is JsonObject ? Text(e, "message") : Text(j, "message") ?? Text(j, "error_description");
            var what = e is JsonObject ? Text(e, "code") : null;
            return $"{message ?? $"HTTP {(int) code}"}{(what is null || message?.Contains(what) == true ? "" : $" ({what})")}";
        }
        catch (JsonException)
        {
            return code == HttpStatusCode.Forbidden ? "Not allowed." : $"HTTP {(int) code}";
        }
    }

    public static string? Text(JsonNode? node, string name) =>
        node is JsonObject o && o.TryGetPropertyValue(name, out var v) && v is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;
}
