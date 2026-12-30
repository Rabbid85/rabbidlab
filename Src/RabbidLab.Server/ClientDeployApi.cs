namespace RabbidLab.Server;

/// <summary>Devices, Deploy: the client on every computer with a GPO. Needs the right to add computers too</summary>
public static class ClientDeployApi
{
    public static void MapClientDeployApi(this WebApplication app)
    {
        app.MapGet("/api/gpo/client", Read);
        app.MapGet("/api/gpo/client/computers", ReadComputers);
        app.MapPost("/api/gpo/client", Deploy);
        app.MapPost("/api/gpo/client/log", ReadLog);
        app.MapPost("/api/gpo/client/stop", Stop);
    }

    private static KnownClients Known(Clients clients) => new(clients.All(), clients.IsOnline);

    private static Task<IResult> Read(HttpContext context, IGroupPolicy policies) =>
        GroupPolicyApi.View(context, async () => Results.Ok(await policies.ClientDeploy(context.RequestAborted)));

    private static Task<IResult> ReadComputers(HttpContext context, DirectoryTools tools, Clients clients) =>
        GroupPolicyApi.View(context, async () => Access.Can(context, Permissions.SeatsAdd)
            ? Results.Ok(await tools.DeployComputers(Known(clients), context.RequestAborted))
            : Access.NotAllowed());

    private static Task<IResult> Deploy(
        ClientDeployForm form,
        HttpContext context,
        IGroupPolicy policies,
        IConfiguration config,
        ActivityLog log) =>
        GroupPolicyApi.Change(context, Permissions.GpoChange, async () =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsAdd) is { } refused)
            {
                return refused;
            }

            if (!File.Exists(ClientFiles.Msi))
            {
                return GroupPolicyApi.Bad("The client installer was not found on this server. Run Setup again to restore it.");
            }

            // the key's fingerprint, a certificate's is only good for one address
            var fingerprint = ClientFiles.KeyFingerprint(config);
            var msi = await File.ReadAllBytesAsync(ClientFiles.Msi, context.RequestAborted);
            var installer = new ClientInstaller(msi, form.Server, fingerprint);
            var id = await policies.DeployClient(installer, form.Login, ActivityLog.Who(context), context.RequestAborted);

            var what = $"client version {Product.ClientVersion} to all computers with the GPO {DirectoryTools.ClientGpoName}";
            log.Record(
                context,
                "users",
                "gpo.client",
                $"Deployed {what}, using server {form.Server}",
                target: DirectoryTools.ClientGpoName);
            return Results.Ok(new { id });
        });

    // connects to that computer as an admin
    private static Task<IResult> ReadLog(
        InstallLogForm form,
        HttpContext context,
        DirectoryTools tools,
        Clients clients,
        ActivityLog log) =>
        GroupPolicyApi.Change(context, Permissions.GpoChange, async () =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsAdd) is { } refused)
            {
                return refused;
            }

            var answer = await tools.ReadInstallLog(form, ActivityLog.Who(context), Known(clients), context.RequestAborted);
            log.Record(
                context,
                "users",
                "gpo.client.log",
                $"Read the client install log on {answer.Computer.Name}",
                target: answer.Computer.Name);
            return Results.Ok(answer);
        });

    private static Task<IResult> Stop(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        GroupPolicyApi.Change(context, Permissions.GpoLink, async () =>
        {
            await policies.StopClientDeploy(form.Login, context.RequestAborted);
            var unlinked = $"Unlinked {DirectoryTools.ClientGpoName} from the domain";
            log.Record(
                context,
                "users",
                "gpo.client.stop",
                $"Stopped deploying the client. {unlinked}",
                target: DirectoryTools.ClientGpoName);
            return Results.Ok(new { });
        });
}
