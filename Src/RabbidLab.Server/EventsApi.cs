using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Event log on the Tools tab</summary>
public static class EventsApi
{
    private static readonly string[] Logs = ["System", "Application", "Security"];
    private static readonly int[] Hours = [1, 24, 168];

    public static void MapEventsApi(this WebApplication app) =>
        app.MapGet("/api/clients/{id}/tools/events", List);

    private static async Task<IResult> List(string id, string? logs, string? levels, int? hours, HttpContext context, Tools tools)
    {
        var order = new AccountOrder
        {
            Action = AccountOrder.Events,
            Space = string.Join(',', LogsIn(logs)),
            Name = string.Join(',', LevelsIn(levels)),
            Query = (Hours.Contains(hours ?? 0) ? hours!.Value : 24).ToString(CultureInfo.InvariantCulture),
        };
        var (answer, refused) = await tools.On(id, context, Tool.Events).Read(order);
        if (refused is not null)
        {
            return refused;
        }

        var events = Tools.Rows(answer!, 6).Select(row => new
        {
            log = row[0],
            level = row[1],
            at = row[2],
            source = row[3],
            id = Tools.Number(row[4]) ?? 0,
            text = row[5],
        });
        return Results.Ok(new { events, more = answer!.More, warning = answer.Warning });
    }

    private static IReadOnlyList<string> LogsIn(string? asked)
    {
        var parts = Parts(asked);
        var logs = Logs.Where(log => parts.Contains(log, StringComparer.OrdinalIgnoreCase)).ToList();
        return logs.Count == 0 ? Logs : logs;
    }

    // 1 is critical, 4 is information
    private static IReadOnlyList<long> LevelsIn(string? asked)
    {
        var parts = Parts(asked).Select(Tools.Number).ToList();
        var levels = new long[] { 1, 2, 3, 4 }.Where(level => parts.Contains(level)).ToList();
        return levels.Count == 0 ? [1, 2, 3] : levels;
    }

    private static string[] Parts(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
