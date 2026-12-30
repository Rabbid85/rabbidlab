namespace RabbidLab.Server;

/// <summary>block and unblock one computer</summary>
public static class NetBlocksApi
{
    public static void MapNetBlocksApi(this WebApplication app)
    {
        app.MapPost("/api/clients/{id}/block", async (
            string id,
            BlockForm form,
            HttpContext context,
            Clients clients,
            Confirmations confirm,
            BlockRequests requests,
            CancellationToken stop) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsBlock) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is not { Approved: not null } client)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices, or is not approved yet." });
            }

            var why = (form.Why ?? "").Trim();
            if ((DeviceGroups.Refuse(context, Permissions.SeatsBlock, [client]) ?? RefuseBlock(client, why)) is { } no)
            {
                return no;
            }
            return await requests.Block(context, client, why, stop);
        });

        app.MapPost("/api/clients/{id}/unblock", async (
            string id,
            HttpContext context,
            Clients clients,
            Confirmations confirm,
            BlockRequests requests,
            CancellationToken stop) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsBlock) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is not { } client)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsBlock, [client]) is { } above)
            {
                return above;
            }
            if (client.Blocked is null)
            {
                return Results.BadRequest(new { error = $"{client.Computer}'s network is not blocked." });
            }
            return await requests.Unblock(context, client, stop);
        });
    }

    private static IResult? RefuseBlock(Client client, string why)
    {
        string? error = null;
        if (NetBlocks.ThisServer(client))
        {
            error = $"{client.Computer} is the {Product.Title} server. It cannot be blocked: nothing could reach {Product.Title} to unblock it.";
        }
        else if (!NetBlocks.Can(client))
        {
            error = $"{client.Computer} has client {client.Version ?? "of an unknown version"}, which cannot block the network. "
                + "Clients update themselves to this server's version within a few minutes of checking in.";
        }
        else if (client.Blocked is not null && client.UnblockAsked is null)
        {
            error = $"{client.Computer}'s network is already blocked.";
        }
        else if (why.Length > NetBlocks.MostWhy)
        {
            error = $"A reason can be up to {NetBlocks.MostWhy} characters.";
        }
        return error is null ? null : Results.BadRequest(new { error });
    }
}
