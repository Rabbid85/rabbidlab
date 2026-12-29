using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>Said is what got undone in a sentence, null when it didn't work</summary>
public sealed record UndoAnswer(IResult Result, string? Said = null);

/// <summary>undoes one change, with the same checks as making it</summary>
public sealed class ChangeUndoer(ChangeJournal journal, IDirectoryUndo directory, ActivityLog log)
{
    public const string Gone = "This change is no longer in the change history. Changes are kept for 30 days.";

    public async Task<UndoAnswer> Undo(HttpContext context, string id)
    {
        if (journal.Find(id) is not { } change)
        {
            return new UndoAnswer(Results.NotFound(new { error = Gone }));
        }

        if (journal.Blocked(change) is { } reason)
        {
            return new UndoAnswer(Results.Conflict(new { error = reason }));
        }

        string? said = null;
        var result = await UsersApi.Try(context, change.Permission, async () =>
        {
            said = await UndoClaimed(context, change);
            return Results.Ok(new { said, undid = journal.View(context, change) });
        }, confirm: change.Confirm);
        return new UndoAnswer(result, said);
    }

    private async Task<string> UndoClaimed(HttpContext context, Change change)
    {
        if (!journal.Claim(change.Id))
        {
            throw new ToolProblem("This change is already being undone.", StatusCodes.Status409Conflict);
        }

        try
        {
            // somebody else could have finished it between the first look and now
            if (journal.Blocked(change) is { } reason)
            {
                throw new ToolProblem(reason, StatusCodes.Status409Conflict);
            }

            ChangeNote.Current?.Undoing(change);
            var said = await directory.Undo(change, context.RequestAborted);
            log.Record(context, "users", "ad.undo", $"Undid: {change.Title}", detail: said);
            journal.SetUndone(change.Id, ActivityLog.Who(context), ChangeNote.Current?.Kept?.Id);
            return said;
        }
        finally
        {
            journal.Release(change.Id);
        }
    }

    /// <summary>digs the message back out of an answer</summary>
    public static string ErrorOf(IResult answer)
    {
        const string Unknown = "The change could not be undone.";
        if (answer is not IValueHttpResult { Value: { } value })
        {
            return Unknown;
        }

        var json = JsonSerializer.SerializeToElement(value);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var error)
            ? error.GetString() ?? ""
            : Unknown;
    }
}
