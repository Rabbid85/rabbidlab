using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>clean, check, eject or unmap. Parts is for clean, User and Path (the share) are for unmap</summary>
public sealed record DriveForm(
    string? What,
    string? Drive,
    List<string>? Parts = null,
    string? User = null,
    string? Path = null);

/// <summary>Drives on the Tools tab</summary>
public static partial class DrivesApi
{
    [GeneratedRegex("^[A-Z]:$")]
    private static partial Regex Letter();

    public static void MapDrivesApi(this WebApplication app)
    {
        app.MapGet("/api/clients/{id}/tools/drives", List);

        app.MapPost("/api/clients/{id}/tools/drives/do", async (
            string id,
            DriveForm form,
            HttpContext context,
            Tools tools,
            DeviceJobs jobs) =>
        {
            var drive = form.Drive?.Trim().ToUpperInvariant() ?? "";
            if (form.What is not ("clean" or "check" or "eject" or "unmap") || !Letter().IsMatch(drive))
            {
                return Results.BadRequest(new { error = "Select a drive, and what to do with it." });
            }

            var computer = tools.On(id, context, Tool.Drives);
            if (form.What == "unmap")
            {
                return await Unmap(computer, drive, form);
            }

            return StartJob(computer, drive, form, jobs);
        });
    }

    private static async Task<IResult> List(string id, HttpContext context, Tools tools)
    {
        var order = new AccountOrder { Action = AccountOrder.Drives };
        var (answer, refused) = await tools.On(id, context, Tool.Drives).Read(order);
        if (refused is not null)
        {
            return refused;
        }

        var drives = Tools.Rows(answer!, 11).Select(row => new
        {
            drive = row[0],
            label = row[1],
            kind = row[2],
            fs = row[3],
            bitlocker = row[4],
            free = Tools.Number(row[5]),
            size = Tools.Number(row[6]),
            disk = row[7],
            health = row[8],
            user = row[9],
            path = row[10],
        });
        return Results.Ok(new { drives });
    }

    // a mapped drive only exists for the person who mapped it, so it has to run as them
    private static async Task<IResult> Unmap(ToolComputer computer, string drive, DriveForm form)
    {
        const string action = "tools.drive.unmap";

        var user = form.User?.Trim() ?? "";
        if (user.Length is 0 or > 256)
        {
            return Results.BadRequest(new { error = "Select whose mapped drive to disconnect." });
        }

        var order = new AccountOrder
        {
            Action = AccountOrder.Shell,
            Query = $"net use {drive} /delete /y",
            Space = "user",
            FullName = user,
        };
        var (_, refused) = await computer.Change(order, why =>
            computer.LogFailure(action, $"Could not disconnect {drive} for {user} on {computer.Name}", why));
        if (refused is not null)
        {
            return refused;
        }

        computer.Log(action, $"Disconnected {drive} for {user} on {computer.Name}", form.Path ?? drive);
        computer.Note("Mapped drive disconnected", $"{drive} for {user}");
        return Results.Ok(new { done = true });
    }

    private static IResult StartJob(ToolComputer computer, string drive, DriveForm form, DeviceJobs jobs)
    {
        if (computer.Refuse(change: true) is { } refused)
        {
            return refused;
        }

        var parts = DriveSteps.Parts.Where(part => form.Parts?.Contains(part.Key) == true).ToList();
        if (form.What == "clean" && parts.Count == 0)
        {
            return Results.BadRequest(new { error = "Choose what to clear." });
        }

        var step = form.What switch
        {
            "clean" => DriveSteps.Clean(drive, [.. parts.Select(part => part.Key)]),
            "check" => DriveSteps.Check(drive),
            _ => DriveSteps.Eject(drive),
        };
        var job = computer.StartJob(jobs, step, TimeSpan.FromHours(4));

        var detail = form.What == "clean" ? string.Join(", ", parts.Select(part => part.Label)) : drive;
        computer.Log($"tools.drive.{form.What}", $"{step.Title} on {computer.Name}", detail);
        computer.Note(step.Title, "Runs as a job.");
        return Results.Ok(new { job = job.Id });
    }
}
