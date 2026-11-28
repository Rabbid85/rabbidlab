using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>
/// The live tools on a computer in Devices: its processes and its services as they are now, ending a process, and
/// starting, stopping or restarting a service. Each tool has its own permission, reaches only computers in the tiers of
/// the role that allows it (Tiers.cs), and goes down the client's open request (ClientCommands), so nothing listens on
/// the computer. Looking is a read. A change takes a fresh confirmation of who's asking (Confirm.cs) and is written to
/// the activity log and to the computer's own activity.
/// </summary>
public static class ToolsApi
{
    /// <summary>The first client with the tools.</summary>
    public static readonly Version From = new(1, 1, 460);

    private static readonly string[] Verbs = ["start", "stop", "restart"];

    public static void MapToolsApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/processes", async (string id, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            var (_, answer, refused) = await Ask(context, id, Permissions.Processes, false, new AccountOrder { Action = AccountOrder.Processes }, clients, commands);
            return refused ?? Results.Ok(new
            {
                processes = (answer!.Rows ?? []).Where(r => r.Count >= 6).Select(r => new { name = r[0], pid = Whole(r[1]), user = r[2], cpu = Part(r[3]), memory = Whole(r[4]), path = r[5] }),
            });
        });

        app.MapPost("/api/clients/{id}/tools/processes/end", async (string id, EndForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var name = form.Name?.Trim() ?? "";
            if (form.Pid <= 4 || name.Length is 0 or > 260)
            {
                return Results.BadRequest(new { error = "Select a process to end." });
            }
            var (c, answer, refused) = await Ask(context, id, Permissions.Processes, true,
                new AccountOrder { Action = AccountOrder.EndProcess, Name = form.Pid.ToString(CultureInfo.InvariantCulture), Query = name }, clients, commands, sent =>
                    log.Record(context, "clients", "tools.process.end", $"Could not end {name} on {sent.Computer}", "failed", sent.Why));
            if (refused is not null)
            {
                return refused;
            }
            log.Record(context, "clients", "tools.process.end", $"Ended {name} on {c!.Computer}", "ok", $"PID {form.Pid}");
            activity.Note(c.Id, DeviceActivity.Task, "Process ended", $"{name}, PID {form.Pid}.", By(context));
            return Results.Ok(new { ended = answer!.Detail ?? name });
        });

        app.MapGet("/api/clients/{id}/tools/services", async (string id, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            var (_, answer, refused) = await Ask(context, id, Permissions.Services, false, new AccountOrder { Action = AccountOrder.Services }, clients, commands);
            return refused ?? Results.Ok(new
            {
                services = (answer!.Rows ?? []).Where(r => r.Count >= 5).Select(r => new { display = r[0], name = r[1], status = r[2], start = r[3], canStop = r[4] == "1" }),
            });
        });

        app.MapPost("/api/clients/{id}/tools/services/do", async (string id, ServiceForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var name = form.Name?.Trim() ?? "";
            if (name.Length is 0 or > 256 || !Verbs.Contains(form.What))
            {
                return Results.BadRequest(new { error = "Select a service, and Start, Stop or Restart." });
            }
            var did = form.What switch { "start" => "Started", "stop" => "Stopped", _ => "Restarted" };
            var (c, answer, refused) = await Ask(context, id, Permissions.Services, true, new AccountOrder { Action = AccountOrder.ServiceDo, Name = name, Query = form.What }, clients, commands, sent =>
                log.Record(context, "clients", $"tools.service.{form.What}", $"Could not {form.What} the service {name} on {sent.Computer}", "failed", sent.Why));
            if (refused is not null)
            {
                return refused;
            }
            var shown = answer!.Detail is { Length: > 0 } display && display != name ? $"{display} ({name})" : name;
            log.Record(context, "clients", $"tools.service.{form.What}", $"{did} the service {shown} on {c!.Computer}");
            activity.Note(c.Id, DeviceActivity.Task, $"Service {did.ToLowerInvariant()}", $"{shown}.", By(context));
            return Results.Ok(new { status = answer.State, display = answer.Detail });
        });
    }

    private static string By(HttpContext context) => context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context);

    private static long Whole(string text) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static double Part(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : 0;

    /// <summary>
    /// One order for one computer: whether this person may, whether the computer can take it now, and its answer. Refused
    /// is what to send when there's no good answer; failed hears why when the computer was asked and couldn't.
    /// </summary>
    private static async Task<(Client? Computer, AccountAnswer? Answer, IResult? Refused)> Ask(HttpContext context, string id, string permission, bool change, AccountOrder order,
        Clients clients, ClientCommands commands, Action<(string Computer, string Why)>? failed = null)
    {
        if ((change ? Access.RefuseUnless(context, permission) : Access.Can(context, permission) ? null : Access.NotAllowed()) is { } refused)
        {
            return (null, null, refused);
        }
        if (clients.Find(id) is not { Approved: not null } c)
        {
            return (null, null, Results.NotFound(new { error = "That computer is no longer in Devices." }));
        }
        if (Tiers.Refuse(context, permission, [c]) is { } above)
        {
            return (c, null, above);
        }
        if (change && context.RequestServices.GetRequiredService<Confirmations>().Refuse(context) is { } unconfirmed)
        {
            return (c, null, unconfirmed);
        }
        if (!Version.TryParse(c.Version, out var v) || v < From)
        {
            return (c, null, Results.Json(new { error = $"The client on {c.Computer} is version {c.Version ?? "unknown"}. The tools require client {From} or later. The client updates automatically." },
                statusCode: StatusCodes.Status409Conflict));
        }
        if (!commands.Listening(c.Id))
        {
            return (c, null, Results.Json(new { error = $"{c.Computer} is not connected." }, statusCode: StatusCodes.Status409Conflict));
        }
        var answer = await commands.Send(c.Id, order, context.RequestAborted);
        if (answer is null)
        {
            var why = $"{c.Computer} did not respond within {ClientCommands.Answer.TotalSeconds:0} seconds. It may have gone offline, or still be working on it.";
            failed?.Invoke((c.Computer, why));
            return (c, null, Results.Json(new { error = why }, statusCode: StatusCodes.Status504GatewayTimeout));
        }
        if (!answer.Ok)
        {
            var why = answer.Error ?? $"{c.Computer} could not complete the operation.";
            failed?.Invoke((c.Computer, why));
            return (c, null, Results.BadRequest(new { error = why }));
        }
        return (c, answer, null);
    }
}

/// <summary>The process to end: its PID, and the name it must still have.</summary>
public sealed record EndForm(int Pid, string? Name);

/// <summary>The service, and start, stop or restart.</summary>
public sealed record ServiceForm(string? Name, string? What);
