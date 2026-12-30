using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>something on the Tools tab: who may use it, and the first client that has it</summary>
public sealed record Tool(string Permission, Version From)
{
    private static readonly Version More = new(1, 1, 466);

    public static readonly Tool Processes = new(Permissions.Processes, new Version(1, 1, 460));
    public static readonly Tool Services = new(Permissions.Services, new Version(1, 1, 460));
    public static readonly Tool Shell = new(Permissions.Shell, new Version(1, 1, 461));
    public static readonly Tool ShellAsUser = new(Permissions.Shell, new Version(1, 1, 462));
    public static readonly Tool Events = new(Permissions.Events, new Version(1, 1, 462));
    public static readonly Tool Files = new(Permissions.Files, More);
    public static readonly Tool Registry = new(Permissions.Registry, More);
    public static readonly Tool Drives = new(Permissions.Drives, More);
    public static readonly Tool Screen = new(Permissions.Screen, More);
    public static readonly Tool Capture = new(Permissions.ScriptsRun, More);
}

/// <summary>gets a tool ready for one computer</summary>
public sealed class Tools(Clients clients, ClientCommands commands, Confirmations confirm, ActivityLog log, DeviceActivity activity)
{
    public ToolComputer On(string id, HttpContext context, Tool tool) =>
        new(context, tool, clients.Find(id), commands, confirm, log, activity);

    /// <summary>is the client new enough for it</summary>
    public static bool Has(Client computer, Tool tool) =>
        Version.TryParse(computer.Version, out var version) && version >= tool.From;

    /// <summary>the rows a client sent back, short ones dropped</summary>
    public static IEnumerable<List<string>> Rows(AccountAnswer answer, int columns) =>
        (answer.Rows ?? []).Where(row => row.Count >= columns);

    /// <summary>clients send every number as text, blank when they don't know</summary>
    public static long? Number(string text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary>one tool on one computer, for whoever is asking</summary>
public sealed class ToolComputer(
    HttpContext context,
    Tool tool,
    Client? found,
    ClientCommands commands,
    Confirmations confirm,
    ActivityLog log,
    DeviceActivity activity)
{
    /// <summary>only there once a check went through</summary>
    public Client Client => found!;

    public string Name => Client.Computer;

    /// <summary>null means go ahead, a change also wants Confirm it's you</summary>
    public IResult? Refuse(bool change)
    {
        if (RefusePermission(change) is { } notAllowed)
        {
            return notAllowed;
        }

        if (found is not { Approved: not null })
        {
            return Results.NotFound(new { error = "That computer is no longer in Devices." });
        }

        if (DeviceGroups.Refuse(context, tool.Permission, [found]) is { } wrongGroup)
        {
            return wrongGroup;
        }

        if (change && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (!Tools.Has(found, tool))
        {
            var version = found.Version ?? "unknown";
            return Problem(
                StatusCodes.Status409Conflict,
                $"The client on {Name} is version {version}. This tool requires client {tool.From} or later. The client updates automatically.");
        }

        return commands.Listening(found.Id) ? null : Problem(StatusCodes.Status409Conflict, $"{Name} is not connected.");
    }

    /// <summary>ask it something, nothing on it changes</summary>
    public Task<ToolAnswer> Read(AccountOrder order) => Send(order, Refuse(change: false), null);

    /// <summary>change something on it, failed gets the reason when it was asked and couldn't</summary>
    public Task<ToolAnswer> Change(AccountOrder order, Action<string> failed) => Send(order, Refuse(change: true), failed);

    /// <summary>the next piece of a change they already confirmed, a big upload can outlast the ten minutes</summary>
    public Task<ToolAnswer> Continue(AccountOrder order, Action<string> failed) => Send(order, Refuse(change: false), failed);

    public void Log(string action, string title, string? detail = null) =>
        log.Record(context, "clients", action, title, "ok", detail, target: Client.Computer);

    public void LogFailure(string action, string title, string detail) =>
        log.Record(context, "clients", action, title, "failed", detail, target: Client.Computer);

    /// <summary>a line on the computer's own Activity tab</summary>
    public void Note(string title, string detail) =>
        activity.Note(Client.Id, DeviceActivity.Task, title, detail, ActivityLog.DisplayName(context));

    /// <summary>for what takes longer than a page should wait</summary>
    public DeviceJob StartJob(DeviceJobs jobs, JobStep step, TimeSpan life) =>
        jobs.Add(new NewDeviceJob(ActivityLog.Who(context), DeviceJobs.Script, step.Title, [step], life), [Client]);

    private IResult? RefusePermission(bool change)
    {
        if (change)
        {
            return Access.RefuseUnless(context, tool.Permission);
        }

        return Access.Can(context, tool.Permission) ? null : Access.NotAllowed();
    }

    private async Task<ToolAnswer> Send(AccountOrder order, IResult? refused, Action<string>? failed)
    {
        if (refused is not null)
        {
            return new ToolAnswer(null, refused);
        }

        var answer = await commands.Send(Client.Id, order, context.RequestAborted);
        if (answer is { Ok: true })
        {
            return new ToolAnswer(answer, null);
        }

        if (answer is null)
        {
            var silence = $"{Name} did not respond within {ClientCommands.Answer.TotalSeconds:0} seconds. It may have gone offline, or still be working on it.";
            failed?.Invoke(silence);
            return new ToolAnswer(null, Problem(StatusCodes.Status504GatewayTimeout, silence));
        }

        var why = answer.Error ?? $"{Name} could not complete the operation.";
        failed?.Invoke(why);
        return new ToolAnswer(null, Problem(StatusCodes.Status400BadRequest, why));
    }

    private static IResult Problem(int status, string error) => Results.Json(new { error }, statusCode: status);
}

/// <summary>one or the other: what the computer said, or what to tell whoever asked</summary>
public sealed record ToolAnswer(AccountAnswer? Answer, IResult? Refused);
