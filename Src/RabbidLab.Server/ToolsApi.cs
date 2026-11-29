using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>
/// The live tools on a computer in Devices: its processes and its services as they are now, ending a process, and
/// starting, stopping or restarting a service. Each tool has its own permission, reaches only computers in the tiers of
/// the role that allows it (Tiers.cs), and goes down the client's open request (ClientCommands), so nothing listens on
/// the computer. Looking is a read, the event log included. A change takes a fresh confirmation of who's asking
/// (Confirm.cs) and is written to the activity log and to the computer's own activity.
/// </summary>
public static class ToolsApi
{
    /// <summary>The first client with the tools.</summary>
    public static readonly Version From = new(1, 1, 460);

    /// <summary>The first client with the command line.</summary>
    public static readonly Version ShellFrom = new(1, 1, 461);

    public const int MostCommand = 4000;

    /// <summary>The first client that reads the event log, and that runs a command as someone who is signed in.</summary>
    public static readonly Version EventsFrom = new(1, 1, 462);
    public static readonly Version AsUserFrom = new(1, 1, 462);

    /// <summary>The first client with Files, Registry, Drives and Screenshot.</summary>
    public static readonly Version MoreFrom = new(1, 1, 466);

    private static readonly string[] Logs = ["System", "Application", "Security"];
    private static readonly int[] Hours = [1, 24, 168];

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

        // The newest events of the computer's logs: which logs, which levels (1 critical to 4 information) and how far
        // back. A read, like the processes.
        app.MapGet("/api/clients/{id}/tools/events", async (string id, string? logs, string? levels, int? hours, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            const StringSplitOptions tidy = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
            List<string> wanted = [.. (logs ?? "").Split(',', tidy).Select(l => Logs.FirstOrDefault(n => n.Equals(l, StringComparison.OrdinalIgnoreCase))).OfType<string>().Distinct()];
            List<int> of = [.. (levels ?? "").Split(',', tidy).Select(t => (int) Whole(t)).Where(n => n is >= 1 and <= 4).Distinct().Order()];
            var back = Hours.Contains(hours ?? 24) ? hours ?? 24 : 24;
            var order = new AccountOrder
            {
                Action = AccountOrder.Events, Space = string.Join(',', wanted.Count == 0 ? [.. Logs] : wanted), Name = string.Join(',', of.Count == 0 ? [1, 2, 3] : of),
                Query = back.ToString(CultureInfo.InvariantCulture),
            };
            var (_, answer, refused) = await Ask(context, id, Permissions.Events, false, order, clients, commands, from: EventsFrom);
            return refused ?? Results.Ok(new
            {
                events = (answer!.Rows ?? []).Where(r => r.Count >= 6).Select(r => new { log = r[0], level = r[1], at = r[2], source = r[3], id = Whole(r[4]), text = r[5] }),
                more = answer.More, warning = answer.Warning,
            });
        });

        // One command on the computer's own command line, as SYSTEM or as someone who is signed in to it. It can run
        // anything there, so it takes its own permission and a fresh confirmation, and what was typed is in the activity
        // log word for word, with who it ran as.
        app.MapPost("/api/clients/{id}/tools/shell", async (string id, ShellForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity) =>
        {
            var command = form.Command?.Trim() ?? "";
            if (command.Length is 0 or > MostCommand)
            {
                return Results.BadRequest(new { error = $"Enter a command of up to {MostCommand:N0} characters." });
            }
            var folder = form.Folder?.Trim() is { Length: > 0 and <= 260 } typed ? typed : null;
            var asUser = form.As == "user";
            var user = asUser && form.User?.Trim() is { Length: > 0 and <= 256 } named ? named : null;
            var who = asUser ? $" as {user ?? "the signed-in user"}" : "";
            var (c, answer, refused) = await Ask(context, id, Permissions.Shell, true,
                new AccountOrder { Action = AccountOrder.Shell, Query = command, Name = folder, Space = asUser ? "user" : null, FullName = user }, clients, commands, sent =>
                    log.Record(context, "clients", "tools.shell", $"Could not run a command on {sent.Computer}{who}", "failed", $"{command} ({sent.Why})"), asUser ? AsUserFrom : ShellFrom);
            if (refused is not null)
            {
                return refused;
            }
            log.Record(context, "clients", "tools.shell", $"Ran a command on {c!.Computer}{who}", "ok", command);
            activity.Note(c.Id, DeviceActivity.Task, $"Command run{who}", command.Length > 200 ? command[..200] + "…" : command, By(context));
            return Results.Ok(new { output = answer!.Detail ?? "", folder = answer.State, exit = answer.Exit, warning = answer.Warning });
        });
    }

    internal static string By(HttpContext context) => context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context);

    private static long Whole(string text) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static double Part(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : 0;

    /// <summary>
    /// Whether this person may use the tool on this computer now, before anything is asked of it: the permission, the
    /// computer's tier, a fresh confirmation for a change, a client new enough (from) and connected.
    /// </summary>
    internal static (Client? Computer, IResult? Refused) Check(HttpContext context, string id, string permission, bool change, Clients clients, ClientCommands commands, Version? from = null)
    {
        if ((change ? Access.RefuseUnless(context, permission) : Access.Can(context, permission) ? null : Access.NotAllowed()) is { } refused)
        {
            return (null, refused);
        }
        if (clients.Find(id) is not { Approved: not null } c)
        {
            return (null, Results.NotFound(new { error = "That computer is no longer in Devices." }));
        }
        if (Tiers.Refuse(context, permission, [c]) is { } above)
        {
            return (c, above);
        }
        if (change && context.RequestServices.GetRequiredService<Confirmations>().Refuse(context) is { } unconfirmed)
        {
            return (c, unconfirmed);
        }
        from ??= From;
        if (!Version.TryParse(c.Version, out var v) || v < from)
        {
            return (c, Results.Json(new { error = $"The client on {c.Computer} is version {c.Version ?? "unknown"}. This tool requires client {from} or later. The client updates automatically." },
                statusCode: StatusCodes.Status409Conflict));
        }
        if (!commands.Listening(c.Id))
        {
            return (c, Results.Json(new { error = $"{c.Computer} is not connected." }, statusCode: StatusCodes.Status409Conflict));
        }
        return (c, null);
    }

    /// <summary>
    /// One order for one computer: whether this person may, whether the computer can take it now, and its answer. Refused
    /// is what to send when there's no good answer; failed hears why when the computer was asked and couldn't.
    /// </summary>
    internal static async Task<(Client? Computer, AccountAnswer? Answer, IResult? Refused)> Ask(HttpContext context, string id, string permission, bool change, AccountOrder order,
        Clients clients, ClientCommands commands, Action<(string Computer, string Why)>? failed = null, Version? from = null)
    {
        var (c, refused) = Check(context, id, permission, change, clients, commands, from);
        if (refused is not null)
        {
            return (c, null, refused);
        }
        var answer = await commands.Send(c!.Id, order, context.RequestAborted);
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

/// <summary>The command, the folder the last one ended in, and with As "user" who it runs as (User, DOMAIN\name): someone signed in to the computer.</summary>
public sealed record ShellForm(string? Command, string? Folder, string? As = null, string? User = null);
