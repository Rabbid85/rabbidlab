using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>no Space means root\cimv2, the class list only looks at the first computer</summary>
public sealed record WmiForm(List<string>? Clients, string? Space, string? Query);

/// <summary>WMI queries, straight to the computers. Only a line in the activity log stays</summary>
public static class WmiApi
{
    public const int MostComputers = 50;

    /// <summary>older clients don't know what we're asking</summary>
    public static readonly Version FirstClient = new(1, 1, 173);

    public static void MapWmiApi(this WebApplication app)
    {
        app.MapPost("/api/devices/wmi", RunQuery);
        app.MapPost("/api/devices/wmi/classes", ListClasses);
    }

    private static async Task<IResult> RunQuery(
        WmiForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsWmi) is { } refused)
        {
            return refused;
        }

        if ((WmiAsk.BadSpace(form.Space) ?? WmiAsk.BadQuery(form.Query)) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var ids = (form.Clients ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (ids.Count == 0)
        {
            return Results.BadRequest(new { error = "Select the computers to query." });
        }

        if (ids.Count > MostComputers)
        {
            return Results.BadRequest(new { error = $"You can query up to {MostComputers} computers at a time." });
        }

        // one they can't see is the same as one that's gone
        var computers = ids
            .Select(clients.Find)
            .Select(client => client is not null && DeviceGroups.Sees(context, client) ? client : null)
            .ToList();
        var order = new AccountOrder { Action = AccountOrder.Wmi, Space = WmiAsk.Space(form.Space), Query = form.Query!.Trim() };
        var names = computers.OfType<Client>().Select(client => client.Computer).ToList();
        log.Record(
            context,
            "clients",
            "devices.wmi",
            $"Ran a WMI query on {NamesOrCount(names)}",
            "ok",
            $"{order.Space}: {order.Query}",
            target: NamesOrCount(names));

        var answers = await Task.WhenAll(computers.Select(client => AskIfAllowed(context, client, order, commands)));
        return Results.Ok(new
        {
            results = ids.Select((id, i) => new
            {
                client = id,
                computer = computers[i]?.Computer ?? "",
                ok = answers[i].Error is null,
                error = answers[i].Error,
                columns = answers[i].Answer?.Columns ?? [],
                kinds = answers[i].Answer?.Kinds ?? [],
                rows = answers[i].Answer?.Rows ?? [],
                more = answers[i].Answer?.More ?? false,
            }),
        });
    }

    // fills the class list, from one computer
    private static async Task<IResult> ListClasses(WmiForm form, HttpContext context, Clients clients, ClientCommands commands)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsWmi) is { } refused)
        {
            return refused;
        }

        if (WmiAsk.BadSpace(form.Space) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var client = clients.Find(form.Clients?.FirstOrDefault() ?? "");
        if (client is not null && DeviceGroups.Refuse(context, Permissions.SeatsWmi, [client]) is { } above)
        {
            return above;
        }

        var space = WmiAsk.Space(form.Space);
        var order = new AccountOrder { Action = AccountOrder.WmiClasses, Space = space };
        var (answer, error) = await Ask(client, order, commands, context.RequestAborted);
        return answer is null
            ? Results.BadRequest(new { error })
            : Results.Ok(new { space, spaces = answer.Spaces ?? [], classes = answer.Classes ?? [] });
    }

    private static async Task<(AccountAnswer? Answer, string? Error)> AskIfAllowed(
        HttpContext context, Client? client, AccountOrder order, ClientCommands commands)
    {
        if (client is not null && !DeviceGroups.Can(context, Permissions.SeatsWmi, client))
        {
            return (null, DeviceGroups.Why(context, [client]));
        }

        return await Ask(client, order, commands, context.RequestAborted);
    }

    private static async Task<(AccountAnswer? Answer, string? Error)> Ask(
        Client? client, AccountOrder order, ClientCommands commands, CancellationToken stop)
    {
        if (client is null)
        {
            return (null, "That computer is no longer in Devices.");
        }

        if (client.Approved is null)
        {
            return (null, "The computer is pending approval.");
        }

        if (!Version.TryParse(client.Version, out var version) || version < FirstClient)
        {
            return (null, $"The client version is {client.Version ?? "too old"}. WMI queries require client {FirstClient} or later. "
                + "The client updates automatically.");
        }

        if (!commands.Listening(client.Id))
        {
            return (null, "The client isn't connected.");
        }

        var answer = await commands.Send(client.Id, order, stop);
        if (answer is null)
        {
            return (null, $"The client did not respond within {ClientCommands.Answer.TotalSeconds:0} seconds.");
        }

        return answer.Ok ? (answer, null) : (null, answer.Error ?? "The query failed.");
    }

    private static string NamesOrCount(List<string> names) => names.Count switch
    {
        0 => "no computers",
        1 => names[0],
        2 => $"{names[0]} and {names[1]}",
        _ => $"{names.Count} computers",
    };
}
