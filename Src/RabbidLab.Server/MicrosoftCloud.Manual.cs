using System.Security.Cryptography.X509Certificates;

namespace RabbidLab.Server;

/// <summary>set up by hand: their admin runs our script, then gives us the two IDs it prints</summary>
public sealed partial class MicrosoftCloud
{
    private const int CheckMinutes = 10;

    /// <summary>carries the public half of a certificate, the private half waits here for the app</summary>
    public string Script()
    {
        lock (gate)
        {
            var saved = file.Read();
            using var waiting = saved.Pending is { } kept ? TryOpen(kept) : null;
            if (waiting is not null)
            {
                return CloudScript.Text(AppName, Convert.ToBase64String(waiting.RawData));
            }

            var made = CloudCertificate.New(AppName);
            saved.Pending = Protect(made.Pfx);
            file.Save(saved);
            return CloudScript.Text(AppName, Convert.ToBase64String(made.Public));
        }
    }

    public CloudConnecting ConnectManual(string by, string tenant, string appId)
    {
        lock (gate)
        {
            if (IsBusy)
            {
                throw new CloudProblem("Microsoft cloud is being connected already. Wait for that to finish, or cancel it.");
            }

            var pending = file.Read().Pending
                ?? throw new CloudProblem("Open Set up manually and run its script first: the script carries the certificate the app signs in with.");
            var connect = new CloudConnecting
            {
                By = by,
                Manual = true,
                Of = ManualSteps,
                Expires = UtcNow.AddMinutes(CheckMinutes),
            };
            connect.Start("Signing in as the app");
            connecting = connect;
            _ = Task.Run(() => FinishManual(connect, tenant, appId, pending));
            return connect;
        }
    }

    // nobody waits for this one either
    private async Task FinishManual(CloudConnecting connect, string tenant, string appId, string pending)
    {
        try
        {
            await Check(connect, tenant, appId, pending);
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

    private async Task Check(CloudConnecting connect, string tenantId, string appId, string pending)
    {
        using var waiting = TryOpen(pending)
            ?? throw new CloudProblem("This server can no longer read the certificate it made. Open Set up manually again for a new script.");
        var token = await FirstToken(waiting, tenantId, appId);
        connect.Finish("Signed in as the app");

        connect.Start("Reading your tenant");
        var tenant = await ReadTenant(token);
        if (!string.Equals(tenant.Id, tenantId, StringComparison.OrdinalIgnoreCase))
        {
            throw new CloudProblem("Could not read the tenant as the app. It needs the Organization.Read.All permission, with admin consent.");
        }

        connect.Finish(tenant.ToString());
        var connection = new CloudFile
        {
            Tenant = tenant.Id,
            TenantName = tenant.Name,
            Domain = tenant.Domain,
            Initial = tenant.Initial,
            AppId = appId,
            Certificate = pending,
            Thumbprint = waiting.Thumbprint,
            Connected = UtcNow,
            ConnectedBy = connect.By,
            Manual = true,
            Permissions = [.. CloudCertificate.PermissionsIn(token) ?? GraphPermissions],
            Role = RoleName,
        };

        // the two lists below only work on a saved connection
        KeepFor(connect, connection);
        connect.Start("Checking Exchange and Azure");
        await TryExchange(connect, connection);
        await TryAzure(connection);
        KeepFor(connect, connection);
        connect.Succeed();
    }

    // a new app takes a minute or so to reach every sign-in server
    private async Task<string> FirstToken(X509Certificate2 waiting, string tenantId, string appId)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                return (await SignInAsApp(waiting, tenantId, appId, GraphScope)).Token;
            }
            catch (CloudProblem e) when (e.Message == CloudHttp.NotYet)
            {
                if (tries >= SettleTries)
                {
                    throw new CloudProblem("Microsoft does not know that app with this server's certificate. Check the two IDs, and that the script you ran was copied from this window.");
                }

                await Task.Delay(Settle);
            }
        }
    }

    private async Task TryExchange(CloudConnecting connect, CloudFile connection)
    {
        try
        {
            await Exchange("Get-AcceptedDomain", most: 1);
            connection.Exchange = true;
            connect.Finish("Exchange");
        }
        catch (CloudProblem e)
        {
            connection.Notes.Add($"Exchange: the app could not read it ({ShortReason(e)}). It needs Exchange.ManageAsApp and the {RoleName} role.");
        }
    }

    private async Task TryAzure(CloudFile connection)
    {
        try
        {
            var subscriptions = await Subscriptions();
            connection.Subscriptions = [.. subscriptions.Select(subscription => subscription.Text("subscriptionId")).OfType<string>()];
            if (connection.Subscriptions.Count == 0)
            {
                connection.Notes.Add("Azure: the app has no subscriptions. Give it the Reader role on a subscription in the Azure portal, under Access control (IAM).");
            }
        }
        catch (CloudProblem e)
        {
            connection.Notes.Add($"Azure: {ShortReason(e)}");
        }
    }

    private static string ShortReason(CloudProblem problem) => problem is CloudUnreachable ? "no answer" : problem.Message;
}
