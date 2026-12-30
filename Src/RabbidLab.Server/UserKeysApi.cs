namespace RabbidLab.Server;

public sealed record KeysForm(Dictionary<string, string>? Keys);

/// <summary>your own keyboard shortcuts, for anyone who is signed in</summary>
public static class UserKeysApi
{
    public static void MapUserKeys(this WebApplication app)
    {
        app.MapGet("/api/me/keys", (HttpContext context, UserKeys keys) => Answer(keys.Of(PersonOf(context))));
        app.MapPost("/api/me/keys", Set);
        app.MapPost("/api/me/keys/reset", Reset);
    }

    private static string PersonOf(HttpContext context) => UserKeys.PersonOf(Who.Of(context.User));

    private static IResult Answer(Dictionary<string, string> keys) => Results.Ok(new { keys });

    private static IResult Set(KeysForm form, HttpContext context, UserKeys keys)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        try
        {
            return Answer(keys.Set(PersonOf(context), form.Keys));
        }
        catch (ToolProblem problem)
        {
            return Results.BadRequest(new { error = problem.Message });
        }
    }

    private static IResult Reset(HttpContext context, UserKeys keys)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        keys.Reset(PersonOf(context));
        return Answer([]);
    }
}
