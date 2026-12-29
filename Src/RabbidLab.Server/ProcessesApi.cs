using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>the pid, and the name it should still have (pids get reused)</summary>
public sealed record EndForm(int Pid, string? Name);

/// <summary>Processes on the Tools tab</summary>
public static class ProcessesApi
{
    public static void MapProcessesApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/processes", List);
        app.MapPost("/api/clients/{id}/tools/processes/end", End);
    }

    private static async Task<IResult> List(string id, HttpContext context, Tools tools)
    {
        var order = new AccountOrder { Action = AccountOrder.Processes };
        var (answer, refused) = await tools.On(id, context, Tool.Processes).Read(order);
        if (refused is not null)
        {
            return refused;
        }

        var processes = Tools.Rows(answer!, 6).Select(row => new
        {
            name = row[0],
            pid = Tools.Number(row[1]) ?? 0,
            user = row[2],
            cpu = Percent(row[3]),
            memory = Tools.Number(row[4]) ?? 0,
            path = row[5],
        });
        return Results.Ok(new { processes });
    }

    private static async Task<IResult> End(string id, EndForm form, HttpContext context, Tools tools)
    {
        const string action = "tools.process.end";

        // 0 and 4 are Windows itself
        var name = form.Name?.Trim() ?? "";
        if (form.Pid <= 4 || name.Length is 0 or > 260)
        {
            return Results.BadRequest(new { error = "Select a process to end." });
        }

        var order = new AccountOrder
        {
            Action = AccountOrder.EndProcess,
            Name = form.Pid.ToString(CultureInfo.InvariantCulture),
            Query = name,
        };
        var computer = tools.On(id, context, Tool.Processes);
        var (answer, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not end {name} on {computer.Name}", why));
        if (refused is not null)
        {
            return refused;
        }

        computer.Log(action, $"Ended {name} on {computer.Name}", $"PID {form.Pid}");
        computer.Note("Process ended", $"{name}, PID {form.Pid}.");
        return Results.Ok(new { ended = answer!.Detail ?? name });
    }

    // NaN isn't JSON
    private static double Percent(string text)
    {
        var isNumber = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent);
        return isNumber && double.IsFinite(percent) ? percent : 0;
    }
}
