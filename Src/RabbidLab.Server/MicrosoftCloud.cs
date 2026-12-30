using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

namespace RabbidLab.Server;

/// <summary>Microsoft 365, Entra ID, Exchange and Azure, read only, through our own app registration in their tenant</summary>
public sealed partial class MicrosoftCloud(DataFolder folder, IDataProtectionProvider protection, CloudHttp http, TimeProvider clock)
{
    /// <summary>the Azure CLI's public client, it's in every tenant and takes http://localhost on any port</summary>
    public const string SignInClient = "04b07795-8ddb-461a-bbee-02f9e1bf7b46";
    public const string GlobalReader = "f2ef992c-3afb-46b9-b7cf-a126ee74c451";
    public const string AzureReader = "acdd72a7-3385-48ef-bd42-f606fba81ae7";

    /// <summary>reads everything, changes nothing, and Exchange takes it from an app</summary>
    public const string RoleName = "Global Reader";

    /// <summary>steps in SetUp, and in Check for an app made by hand</summary>
    public const int Steps = 5;
    public const int ManualSteps = 3;

    private const string Login = "https://login.microsoftonline.com";
    private const string AdminSignIn = $"{Login}/organizations/oauth2/v2.0";
    private const string Graph = "https://graph.microsoft.com/v1.0";
    private const string GraphScope = "https://graph.microsoft.com/.default";
    private const string Arm = "https://management.azure.com";
    private const string ArmScope = $"{Arm}/.default";
    private const string Outlook = "https://outlook.office365.com";

    /// <summary>what the pages read, plus the right to delete itself and nothing else</summary>
    public static readonly IReadOnlyList<string> GraphPermissions =
    [
        "User.Read.All",
        "Group.Read.All",
        "Device.Read.All",
        "Organization.Read.All",
        "RoleManagement.Read.Directory",
        "Application.ReadWrite.OwnedBy",
    ];

    /// <summary>what an app has when its file doesn't say, the first ones got all this</summary>
    public static readonly IReadOnlyList<string> FirstPermissions =
    [
        "User.ReadWrite.All",
        "User-PasswordProfile.ReadWrite.All",
        "User.RevokeSessions.All",
        "LicenseAssignment.ReadWrite.All",
        "Group.ReadWrite.All",
        "Device.ReadWrite.All",
        "Organization.Read.All",
        "Reports.Read.All",
        "AuditLog.Read.All",
        "Policy.Read.All",
        "RoleManagement.Read.Directory",
        "IdentityRiskyUser.Read.All",
        "Application.Read.All",
        "Application.ReadWrite.OwnedBy",
    ];

    private readonly JsonFile<CloudFile> file = folder.Json<CloudFile>("cloud.json", JsonStyle.Indented);
    private readonly IDataProtector protector = protection.CreateProtector("RabbidLab.MicrosoftCloud");
    private readonly Lock gate = new();
    private readonly Dictionary<string, (string Token, DateTime Until)> tokens = [];
    private CloudConnecting? connecting;
    private X509Certificate2? certificate;

    /// <summary>how long somebody gets to sign in at Microsoft</summary>
    public TimeSpan SignInTime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>how long and how often to wait for a new app's first token, tests shorten it</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(10);
    public int SettleTries { get; set; } = 9;

    public static string AppName => $"{Product.Title} ({Environment.MachineName})";

    public bool Connected => Now() is { AppId: not null, Tenant: not null, Certificate: not null };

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

    /// <summary>the one under way, null when its time ran out</summary>
    public CloudConnecting? Active
    {
        get
        {
            lock (gate)
            {
                return IsBusy ? connecting : null;
            }
        }
    }

    private bool IsBusy => connecting is { Finished: false } current && current.Expires > UtcNow;

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public static IReadOnlyList<string> Granted(CloudFile connection) =>
        connection.Permissions.Count > 0 ? connection.Permissions : FirstPermissions;

    public static string RoleOf(CloudFile connection) => connection.Role ?? "Exchange Administrator";

    public CloudFile Now()
    {
        lock (gate)
        {
            return file.Read();
        }
    }

    /// <summary>forgets the connection and deletes our app in their tenant, says so when that second part didn't work</summary>
    public async Task<string?> Disconnect()
    {
        lock (gate)
        {
            connecting?.Stop.Cancel();
            connecting = null;
        }

        var problem = await TryDeleteApp(Now());
        Keep(new CloudFile());
        return problem;
    }

    /// <summary>a token for the app itself, kept until 5 minutes before it runs out</summary>
    public async Task<string> Token(string scope)
    {
        X509Certificate2 current;
        CloudFile connection;
        lock (gate)
        {
            connection = file.Read();
            if (connection.Tenant is null || connection.AppId is null || connection.Certificate is null)
            {
                throw new CloudProblem("Microsoft cloud is not connected.");
            }

            if (tokens.TryGetValue(scope, out var kept) && kept.Until > UtcNow)
            {
                return kept.Token;
            }

            current = certificate ??= TryOpen(connection.Certificate)
                ?? throw new CloudProblem("This server can no longer read the app's certificate, so Microsoft cloud has to be connected again.");
        }

        var (token, seconds) = await SignInAsApp(current, connection.Tenant, connection.AppId, scope);
        lock (gate)
        {
            tokens[scope] = (token, UtcNow.AddSeconds(seconds - 300));
        }

        return token;
    }

    private async Task<(string Token, int Seconds)> SignInAsApp(X509Certificate2 current, string tenant, string appId, string scope)
    {
        var audience = $"{Login}/{tenant}/oauth2/v2.0/token";
        var answer = await http.SignIn(audience, new()
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = appId,
            ["scope"] = scope,
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = CloudCertificate.Sign(current, appId, audience, clock.GetUtcNow()),
        });
        var token = answer.Text("access_token") ?? throw new CloudProblem("Microsoft did not give the app a token.");
        return (token, (int) (answer.Number("expires_in") ?? 3600));
    }

    private async Task<string?> TryDeleteApp(CloudFile connection)
    {
        if (connection.AppId is null || connection.Tenant is null)
        {
            return null;
        }

        var app = connection.AppObjectId is { } id ? $"applications/{id}" : $"applications(appId='{connection.AppId}')";
        try
        {
            await http.Send(HttpMethod.Delete, $"{Graph}/{app}", await Token(GraphScope));
            return null;
        }
        catch (CloudProblem e)
        {
            return $"The app registration {connection.AppId} could not be deleted ({e.Message}). Delete it in the Microsoft Entra admin center, under App registrations.";
        }
    }

    // tokens and certificate of the one before are no good for this one
    private void Keep(CloudFile connection)
    {
        lock (gate)
        {
            file.Save(connection);
            certificate = null;
            tokens.Clear();
        }
    }

    // not when somebody disconnected in the meantime
    private void KeepFor(CloudConnecting connect, CloudFile connection)
    {
        lock (gate)
        {
            connect.Stop.Token.ThrowIfCancellationRequested();
            Keep(connection);
        }
    }

    private async Task<CloudTenant> ReadTenant(string token)
    {
        var answer = await http.Send(HttpMethod.Get, $"{Graph}/organization?$select=id,displayName,verifiedDomains", token);
        var tenant = answer.Items("value").FirstOrDefault();
        var domains = tenant.Items("verifiedDomains").ToList();
        return new CloudTenant(
            Id: tenant.Text("id"),
            Name: tenant.Text("displayName"),
            Domain: domains.FirstOrDefault(domain => domain.IsTrue("isDefault")).Text("name"),
            Initial: domains.FirstOrDefault(domain => domain.IsTrue("isInitial")).Text("name"));
    }

    private string Protect(byte[] pfx) => Convert.ToBase64String(protector.Protect(pfx));

    // null when this server lost the keys it was encrypted with
    private X509Certificate2? TryOpen(string kept)
    {
        try
        {
            return X509CertificateLoader.LoadPkcs12(protector.Unprotect(Convert.FromBase64String(kept)), null);
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private sealed record CloudTenant(string? Id, string? Name, string? Domain, string? Initial)
    {
        public override string ToString() => $"Tenant {Name} ({Domain})";
    }
}
