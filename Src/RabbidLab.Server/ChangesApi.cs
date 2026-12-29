using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace RabbidLab.Server;

/// <summary>AD changes we made, and undoing them</summary>
public static class ChangesApi
{
    private const int MostAtOnce = 200;

    public static void MapChangesApi(this WebApplication app)
    {
        app.MapGet("/api/changes", GetChanges);
        app.MapGet("/api/changes/{id}", GetChange);
        app.MapPost("/api/changes/undo", UndoSeveral);
        app.MapPost("/api/changes/{id}/undo", async (string id, HttpContext context, ChangeUndoer undoer) =>
            (await undoer.Undo(context, id)).Result);
    }

    private static IResult GetChange(string id, HttpContext context, ChangeJournal journal)
    {
        if (journal.Find(id) is not { } change)
        {
            return Results.NotFound(new { error = ChangeUndoer.Gone });
        }

        return CanSee(context, change) ? Results.Ok(journal.View(context, change)) : Access.NotAllowed();
    }

    private static IResult GetChanges(string? dn, string? guid, HttpContext context, ChangeJournal journal)
    {
        if (string.IsNullOrWhiteSpace(dn) && string.IsNullOrWhiteSpace(guid))
        {
            return Results.BadRequest(new { error = "Specify the object's distinguished name." });
        }

        if (!Access.Can(context, Permissions.ActivityView) && !Access.Can(context, Permissions.AdView))
        {
            return Access.NotAllowed();
        }

        var changes = journal.For(dn?.Trim(), guid?.Trim()).Where(change => CanSee(context, change));
        return Results.Ok(changes.Select(change => journal.View(context, change)));
    }

    // the whole activity log, or just AD where the object is
    private static bool CanSee(HttpContext context, Change change)
    {
        if (Access.Can(context, Permissions.ActivityView))
        {
            return true;
        }

        if (!Access.Can(context, Permissions.AdView))
        {
            return false;
        }

        var roles = context.RequestServices.GetRequiredService<Roles>();
        var reach = roles.Reach(Who.Of(context.User), Permissions.AdView);
        return reach is null || reach.Any(place => Ldap.Under(change.Object.Dn, place));
    }

    private static async Task<IResult> UndoSeveral(
        UndoForm form,
        HttpContext context,
        ChangeJournal journal,
        ChangeUndoer undoer,
        Confirmations confirmations)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var ids = (form.Ids ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList();
        if (ids.Count is 0 or > MostAtOnce)
        {
            return Results.BadRequest(new { error = $"Select between 1 and {MostAtOnce} changes to undo." });
        }

        // ask for the password once up front, not halfway through
        var changes = ids.Select(journal.Find).OfType<Change>();
        var needsConfirm = changes.Any(change => change.Confirm && journal.Blocked(change) is null);
        if (needsConfirm && confirmations.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        // newest first, or an older value lands on top of a newer one
        var results = new List<object>();
        var undone = new List<string>();
        foreach (var id in ids.OrderByDescending(id => journal.Find(id)?.At ?? DateTime.MinValue))
        {
            var answer = await undoer.Undo(context, id);
            if (answer.Said is { } said)
            {
                undone.Add(said);
                results.Add(new { id, ok = true, said });
            }
            else
            {
                results.Add(new { id, ok = false, error = ChangeUndoer.ErrorOf(answer.Result) });
            }
        }

        return Results.Ok(new { results, done = undone.Count, said = Summarize(undone) });
    }

    private static string? Summarize(List<string> undone) => undone.Count switch
    {
        0 => null,
        1 => undone[0],
        _ => $"{undone.Count} changes were undone.",
    };

    /// <summary>puts the change into the answer, so the page can offer Undo right away</summary>
    internal static IResult With(HttpContext context, IResult answer, ChangeBrief change)
    {
        context.Response.Headers["X-Change"] = change.Id;
        if (answer is IStatusCodeHttpResult { StatusCode: not (null or StatusCodes.Status200OK) })
        {
            return answer;
        }

        var options = context.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var json = answer switch
        {
            IValueHttpResult { Value: { } value } => JsonSerializer.SerializeToNode(value, value.GetType(), options),
            Ok => new JsonObject(),
            _ => null,
        };

        // a plain list has no room for it, those only get the header
        if (json is not JsonObject body)
        {
            return answer;
        }

        body["change"] = JsonSerializer.SerializeToNode(change, options);
        return Results.Json(body, options);
    }
}
