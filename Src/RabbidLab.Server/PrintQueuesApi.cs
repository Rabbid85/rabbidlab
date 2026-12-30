namespace RabbidLab.Server;

public sealed record JobActionForm(string? Share, List<int>? Ids, string? Action);

public sealed record QueueActionForm(string? Share, string? Action);

public sealed record KeepForm(int Days);

/// <summary>print queues and what was printed</summary>
public static class PrintQueuesApi
{
    private const int MostJobs = 200;
    private const int MostRows = 5000;

    // action to what the activity log says
    private static readonly Dictionary<string, string> JobActions = new()
    {
        ["pause"] = "Paused",
        ["resume"] = "Resumed",
        ["restart"] = "Restarted",
        ["cancel"] = "Cancelled",
    };

    private static readonly Dictionary<string, string> PrinterActions = new()
    {
        ["pause"] = "Paused printing",
        ["resume"] = "Resumed printing",
        ["purge"] = "Cancelled all print jobs",
    };

    public static void AddPrintQueues(this IServiceCollection services)
    {
        services.AddSingleton<IPrintQueueProbe>(_ => OperatingSystem.IsWindows() ? new WindowsPrintQueueProbe() : new NoPrintQueueProbe());
        services.AddSingleton<IPrintLog>(_ => OperatingSystem.IsWindows() ? new WindowsPrintLog() : new NoPrintLog());
        services.AddSingleton<PrintHistory>();
        services.AddSingleton<PrintQueues>();
        services.AddHostedService<PrintHistoryWorker>();
    }

    public static void MapPrintQueuesApi(this WebApplication app)
    {
        app.MapGet("/api/devices/printers/queue", ReadQueue);
        app.MapPost("/api/devices/printers/queue", ChangePrinter);
        app.MapGet("/api/devices/printers/jobs", ReadAll);
        app.MapPost("/api/devices/printers/jobs", ChangeJobs);
        app.MapGet("/api/devices/printers/history", History);
        app.MapPost("/api/devices/printers/history/keep", SetKeep);
    }

    private static async Task<IResult> ReadQueue(string? share, HttpContext context, PrintQueues queues)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }
        return queues.Find(share) is { } printer ? Results.Ok(await queues.Read(printer)) : UnknownPrinter();
    }

    private static async Task<IResult> ReadAll(HttpContext context, PrintQueues queues) =>
        Access.Can(context, Permissions.SeatsView) ? Results.Ok(await queues.ReadAll()) : Access.NotAllowed();

    private static async Task<IResult> ChangeJobs(JobActionForm form, HttpContext context, PrintQueues queues, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsPrinters) is { } refused)
        {
            return refused;
        }

        var action = form.Action?.Trim().ToLowerInvariant() ?? "";
        if (!JobActions.TryGetValue(action, out var verb) || form.Ids is not { Count: > 0 and <= MostJobs } ids)
        {
            return BadRequest($"Select between 1 and {MostJobs} jobs, and pause, resume, restart or cancel.");
        }

        if (queues.Find(form.Share) is not { } printer)
        {
            return UnknownPrinter();
        }

        Dictionary<int, string?> results;
        try
        {
            results = await queues.ChangeJobs(printer, ids, action, ActivityLog.Who(context));
        }
        catch (ToolProblem e)
        {
            return Results.Json(new { error = e.Message }, statusCode: e.Status);
        }

        var done = results.Values.Count(problem => problem is null);
        var problems = results.Values.OfType<string>().Distinct().ToList();
        var worst = done > 0 ? "warning" : "failed";
        log.Record(
            context,
            "clients",
            $"printers.jobs.{action}",
            $"{verb} {done} print {(done == 1 ? "job" : "jobs")} on {printer.Name} ({printer.Server})",
            problems.Count == 0 ? "ok" : worst,
            problems.Count == 0 ? null : string.Join(" ", problems),
            target: printer.Name);
        return Results.Ok(new
        {
            done,
            problems,
            results = results.Select(result => new { id = result.Key, error = result.Value }),
        });
    }

    private static async Task<IResult> ChangePrinter(QueueActionForm form, HttpContext context, PrintQueues queues, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsPrinters) is { } refused)
        {
            return refused;
        }

        var action = form.Action?.Trim().ToLowerInvariant() ?? "";
        if (!PrinterActions.TryGetValue(action, out var what))
        {
            return BadRequest("Pause, resume or cancel all jobs.");
        }

        if (queues.Find(form.Share) is not { } printer)
        {
            return UnknownPrinter();
        }

        string? problem;
        try
        {
            problem = await queues.ChangePrinter(printer, action);
        }
        catch (ToolProblem e)
        {
            return Results.Json(new { error = e.Message }, statusCode: e.Status);
        }

        var title = $"{what} on {printer.Name} ({printer.Server})";
        log.Record(context, "clients", $"printers.queue.{action}", title, problem is null ? "ok" : "failed", problem, target: printer.Name);
        return problem is null ? Results.Ok(new { }) : BadRequest(problem);
    }

    private static IResult History(
        string? share, int? count, HttpContext context, PrintQueues queues, PrintHistory history, PrintServers servers)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var printer = share is null ? null : queues.Find(share);
        if (share is not null && printer is null)
        {
            return UnknownPrinter();
        }

        var state = history.State();
        var hosts = servers.Known().Servers
            .Where(server => printer is null || string.Equals(server.Server, printer.Server, StringComparison.OrdinalIgnoreCase))
            .Select(server =>
            {
                var log = state.Servers.GetValueOrDefault(server.Host);
                return new { server = server.Server, host = server.Host, problem = log?.Problem, read = log?.At };
            });
        return Results.Ok(new
        {
            rows = history.Jobs(printer).Take(Math.Clamp(count ?? MostRows, 0, MostRows)),
            keep = state.Keep,
            choices = PrintHistory.KeepChoices,
            servers = hosts,
        });
    }

    private static IResult SetKeep(KeepForm form, HttpContext context, PrintHistory history, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
        {
            return refused;
        }

        if (!PrintHistory.KeepChoices.Contains(form.Days))
        {
            return BadRequest("Keep print job history for 5, 15, 30, 60 or 90 days.");
        }

        history.SetKeep(form.Days);
        log.Record(context, "admin", "printers.history.keep", $"Set print job history to be kept for {form.Days} days");
        return Results.Ok(new { keep = form.Days });
    }

    private static IResult UnknownPrinter() =>
        Results.NotFound(new { error = "That printer is not shared by a print server Rabbid Lab knows." });

    private static IResult BadRequest(string error) => Results.BadRequest(new { error });
}
