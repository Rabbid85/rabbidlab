namespace RabbidLab.Server;

/// <summary>Confirm it's you</summary>
public static class ConfirmApi
{
    public static void MapConfirmApi(this WebApplication app)
    {
        app.MapGet("/api/confirm", (HttpContext context, Confirmations confirm) =>
            Results.Ok(new { until = confirm.Until(context), method = confirm.Method(context.User) }));

        app.MapPost("/api/confirm", async (ConfirmForm form, HttpContext context, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }

            if (await confirm.Confirm(context, form.Code, form.Password, context.RequestAborted) is { } problem)
            {
                log.Record(context, "access", "confirm.failed", "Identity confirmation failed", "failed", problem);
                return Results.BadRequest(new { error = problem });
            }

            return Results.Ok(new { until = confirm.Until(context) });
        });
    }
}
