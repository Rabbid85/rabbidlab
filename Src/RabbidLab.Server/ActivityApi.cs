using System.Text;

namespace RabbidLab.Server;

/// <summary>the log's filters as they come in the address</summary>
public sealed record ActivityQuery(string? Kind, string? By, string? Q, DateTime? Since, DateTime? Until, bool? Problems)
{
    public ActivityFilter Filter() => new(
        Kind,
        By is { Length: > 0 } ? By : null,
        Q,
        Since?.ToUniversalTime(),
        Problems == true,
        Until?.ToUniversalTime());
}

public static class ActivityApi
{
    public static void MapActivityApi(this WebApplication app)
    {
        app.MapGet("/api/activity", Recent);
        app.MapGet("/api/activity/find", Find);
        app.MapGet("/api/activity/summary", Summarize);
        app.MapGet("/api/activity/list", List);
    }

    // everything on the Activity page. All is for Export, the page itself gets the newest
    private static IResult List(DateTime? since, string? known, bool? all, HttpContext context)
    {
        var list = new ActivityList(context);
        if (!list.SeesAnything)
        {
            return Access.NotAllowed();
        }
        return Results.Ok(list.Read(since?.ToUniversalTime(), known, all == true ? int.MaxValue : ActivityList.Most));
    }

    private static IResult Recent(int? count, HttpContext context, ActivityLog activity)
    {
        if (!Access.Can(context, Permissions.ActivityView))
        {
            return Access.NotAllowed();
        }
        return Results.Ok(activity.Recent(Math.Clamp(count ?? 100, 1, 1000)));
    }

    private static IResult Find(
        [AsParameters] ActivityQuery query,
        int? count,
        HttpContext context,
        ActivityLog activity,
        ChangeJournal changes)
    {
        if (!Access.Can(context, Permissions.ActivityView))
        {
            return Access.NotAllowed();
        }

        var page = activity.Find(query.Filter(), Math.Clamp(count ?? 50, 1, 5000));
        return Results.Ok(page with { Changes = changes.Briefs(context, page.Entries) });
    }

    private static IResult Summarize([AsParameters] ActivityQuery query, HttpContext context, ActivityLog activity)
    {
        if (!Access.Can(context, Permissions.ActivityView))
        {
            return Access.NotAllowed();
        }
        return Results.Ok(ActivitySummary.Of(activity.FindAll(query.Filter())));
    }

    /// <summary>starts with a byte order mark, or Excel gets the accents wrong</summary>
    public static byte[] Csv(IEnumerable<ActivityEntry> entries)
    {
        var csv = new StringBuilder("Time (UTC),User,From,Area,Action,Result,Details\r\n");
        foreach (var entry in entries)
        {
            string?[] values =
            [
                entry.At.ToString("yyyy-MM-dd HH:mm:ss"),
                entry.By,
                entry.From,
                entry.Area,
                entry.Title,
                entry.Result,
                entry.Detail,
            ];
            csv.AppendJoin(',', values.Select(Cell)).Append("\r\n");
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    private static string Cell(string? value)
    {
        var text = value ?? "";

        // Excel runs a cell that starts with one of these
        if (text.Length > 0 && "=+-@".Contains(text[0]))
        {
            text = "'" + text;
        }
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}
