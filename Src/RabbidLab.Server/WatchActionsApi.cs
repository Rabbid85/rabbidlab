using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed record AllowForm(bool Everywhere);

/// <summary>what you can do about a watched program that was seen: end it, or allow it</summary>
public static class WatchActionsApi
{
    /// <summary>older clients don't say which process it was, and end what's allowed</summary>
    public static readonly Version Since = new(1, 1, 649);

    private const string EndAction = "watch.end";

    public static void MapWatchActionsApi(this WebApplication app)
    {
        app.MapPost("/api/devices/watch/seen/{id}/end", End);
        app.MapPost("/api/devices/watch/seen/{id}/allow", Allow);
        app.MapPost("/api/devices/watch/allowed/{id}/delete", Disallow);
    }

    /// <summary>for the red bar: what it's about, and what this person may do. Null when it isn't about a program</summary>
    public static object? View(BannerItem item, HttpContext context, Watching watching, Clients clients)
    {
        if (item.Sighting is null || watching.FindSeen(item.Sighting) is not { } seen)
        {
            return null;
        }

        var client = clients.Find(seen.Client);
        var isRunning = IsProcess(seen) && !seen.Ended && !seen.Gone;
        var canUse = client is { Approved: not null };
        return new
        {
            seen.Id,
            name = seen.ProgramName,
            seen.Client,
            seen.Computer,
            seen.User,
            seen.Path,
            isProcess = IsProcess(seen),
            isCommand = seen.By == WatchBy.Command,
            seen.Ended,
            seen.EndProblem,
            seen.FileBlocked,
            seen.Gone,
            blocked = client?.Blocked is not null,
            canEnd = canUse && isRunning && DeviceGroups.Can(context, Permissions.Processes, client!),
            canTell = CanTell(seen),
            canBlock = canUse
                && client!.Blocked is null
                && !NetBlocks.ThisServer(client)
                && NetBlocks.Can(client)
                && DeviceGroups.Can(context, Permissions.SeatsBlock, client),
            canAllow = !isRunning
                && seen.Path is not null
                && Access.Can(context, Permissions.SeatsWatch)
                && watching.All().Exists(program => program.Id == seen.Program),
        };
    }

    private static async Task<IResult> End(string id, HttpContext context, Watching watching, Tools tools, Banners banners)
    {
        if (watching.FindSeen(id) is not { } seen)
        {
            return NotThere();
        }

        var computer = tools.On(seen.Client, context, Tool.Processes);
        if (computer.Refuse(change: true) is { } refused)
        {
            return refused;
        }
        if (!IsProcess(seen))
        {
            return Results.BadRequest(new { error = "That was a file or an installed app, there is no program to end." });
        }
        if (!CanTell(seen))
        {
            return Results.BadRequest(new
            {
                error = $"The client on {seen.Computer} was older than {Since} and did not say which {FileName(seen)} it was. End it on the computer's Tools tab.",
            });
        }

        // a word in the command matched: only the ones we were told about, never every PowerShell
        var (processes, unread) = seen.By == WatchBy.Command ? (seen.Processes, null) : await FindRunning(computer, seen);
        if (unread is not null)
        {
            return unread;
        }

        var ended = 0;
        IResult? problem = null;
        foreach (var process in processes)
        {
            var order = new AccountOrder
            {
                Action = AccountOrder.EndProcess,
                Name = process.Pid.ToString(CultureInfo.InvariantCulture),
                Query = FileName(seen),
                Started = process.Started,
            };
            var (answer, failed) = await computer.Change(order, why =>
                computer.LogFailure(EndAction, $"Could not end {FileName(seen)} on {computer.Name}", why));
            if (answer is { State: AccountAnswer.Gone })
            {
                continue;
            }
            if (failed is null)
            {
                ended++;
            }
            problem ??= failed;
        }

        if (ended > 0)
        {
            computer.Log(EndAction, $"Ended {FileName(seen)} on {computer.Name}", $"{seen.ProgramName}, {seen.Path}");
            computer.Note("Program ended", $"{seen.ProgramName}, {seen.Path}.");
        }
        if (problem is not null)
        {
            return problem;
        }

        watching.Stopped(id, isEnded: ended > 0);
        banners.Redraw();
        return Results.Ok(new { ended });
    }

    // the same file, run by the same user
    private static async Task<(List<SeenProcess> Processes, IResult? Problem)> FindRunning(ToolComputer computer, Sighting seen)
    {
        var (answer, failed) = await computer.Read(new AccountOrder { Action = AccountOrder.Processes });
        if (failed is not null)
        {
            return ([], failed);
        }

        var processes = Tools.Rows(answer!, 6)
            .Where(row => string.Equals(row[5], seen.Path, StringComparison.OrdinalIgnoreCase))
            .Where(row => seen.User is null || IsSameUser(row[2], seen.User))
            .Select(row => new SeenProcess((int)(Tools.Number(row[1]) ?? 0), ""))
            .Where(process => process.Pid > 4)
            .ToList();
        return (processes, null);
    }

    private static IResult Allow(
        string id,
        AllowForm form,
        HttpContext context,
        Watching watching,
        Clients clients,
        Confirmations confirm,
        ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.SeatsWatch) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }
        if (watching.FindSeen(id) is not { } seen || DeviceGroups.HiddenIds(context).Contains(seen.Client))
        {
            return NotThere();
        }
        if (watching.Allow(seen, form.Everywhere, ActivityLog.Who(context)) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var where = form.Everywhere ? "all computers" : seen.Computer;
        var what = seen.By == WatchBy.Command ? $"a command that matched {seen.ProgramName}" : seen.ProgramName;
        var detail = seen.By == WatchBy.Command ? $"{seen.Path}: {seen.Command}" : seen.Path;
        log.Record(context, "clients", "watch.allow", $"Allowed {what} on {where}", "ok", detail, target: where);

        var isOld = clients.All()
            .Where(client => form.Everywhere || client.Id == seen.Client)
            .Any(client => !Version.TryParse(client.Version, out var version) || version < Since);
        return Results.Ok(new { waits = isOld ? Since.ToString() : null });
    }

    private static IResult Disallow(string id, HttpContext context, Watching watching, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.SeatsWatch) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }
        if (watching.Disallow(id) is not var (program, allowed))
        {
            return Results.NotFound(new { error = "It is no longer allowed." });
        }

        var what = $"No longer allowed {program.Name} on {allowed.Computer ?? "all computers"}";
        log.Record(context, "clients", "watch.allow", what, "ok", allowed.Path, target: allowed.Computer ?? "all computers");
        return Results.Ok();
    }

    private static bool IsProcess(Sighting seen) => seen.How is Watching.Started or Watching.Running;

    private static bool CanTell(Sighting seen) => seen.By != WatchBy.Command || seen.Processes.Count > 0;

    private static string FileName(Sighting seen) => (seen.Path ?? seen.ProgramName).Split('\\')[^1];

    private static bool IsSameUser(string running, string seen)
    {
        const string windows = @"NT AUTHORITY\";
        return string.Equals(
            running.Replace(windows, "", StringComparison.OrdinalIgnoreCase),
            seen.Replace(windows, "", StringComparison.OrdinalIgnoreCase),
            StringComparison.OrdinalIgnoreCase);
    }

    private static IResult NotThere() => Results.NotFound(new { error = "It was not seen, or that was too long ago." });
}
