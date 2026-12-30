using System.Globalization;
using System.Net;

namespace RabbidLab.Server;

/// <summary>the activity report as an email, with every entry in a CSV file</summary>
public static class ReportMail
{
    /// <summary>Microsoft 365 takes 3 MB at most</summary>
    public const int MostCsv = 2_500_000;

    private const int MaxProblems = 10;

    // most mail programs only do styles on the element itself
    private const string Heading =
        "padding:6px 14px 6px 0;border-bottom:1px solid #1B1D29;"
        + "text-align:left;font-size:12px;white-space:nowrap";
    private const string Cell = "padding:5px 14px 5px 0;border-bottom:1px solid #E3E5EC;font-size:13px;vertical-align:top";
    private const string Red = ";color:#B4232F";

    public static MailNote Build(IReadOnlyList<ActivityEntry> entries, string period, TimeZoneInfo zone, bool isTest)
    {
        var summary = ActivitySummary.Of(entries);
        var (csv, attached) = CsvThatFits(entries);

        var fileName = $"activity-report-{period.Replace(",", "").Replace(' ', '-').ToLowerInvariant()}.csv";
        var html = $"""
            <div style="font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1B1D29;max-width:680px">
              <div style="color:#6B7088;font-size:12px">{Text(Product.Lab)}{(isTest ? " · Test report" : "")}</div>
              <h1 style="margin:4px 0 2px;font-size:22px;color:#111">Activity report</h1>
              <p style="margin:0 0 12px;color:#444955">{Text(period)}. {Sentence(summary)}</p>
              {Totals(summary)}
              {Title("By user")}
              {UserTable(summary)}
              {Title("By area")}
              {AreaTable(summary)}
              {Title("Warnings and failures")}
              {ProblemTable(entries, summary.Problems, zone)}
              {Footer(attached, entries.Count)}
            </div>
            """;

        return new MailNote(
            $"Activity report: {period}{(isTest ? " (test)" : "")}",
            "note",
            [("Period", period), .. Numbers(summary).Select(number => (number.Label, Number(number.Value)))],
            Html: html,
            Files: [new MailFile(fileName, "text/csv", csv)]);
    }

    // the newest ones stay when it's too big
    private static (byte[] Csv, int Entries) CsvThatFits(IReadOnlyList<ActivityEntry> entries)
    {
        var csv = ActivityApi.Csv(entries);
        var count = entries.Count;
        while (csv.Length > MostCsv && count > 0)
        {
            count = (int) (count * ((double) MostCsv / csv.Length) * 0.95);
            csv = ActivityApi.Csv(entries.Take(count));
        }
        return (csv, count);
    }

    private static string Text(string? value) => WebUtility.HtmlEncode(value ?? "");

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static (string Label, int Value)[] Numbers(ActivitySummary summary) =>
    [
        ("Entries", summary.Total),
        ("Sign-ins", summary.SignIns),
        ("Changes", summary.Changes),
        ("Problems", summary.Problems),
    ];

    private static string Sentence(ActivitySummary summary)
    {
        if (summary.Total == 0)
        {
            return "No entries.";
        }

        var signIns = PlainText.Count(summary.SignIns, "sign-in", "sign-ins");
        var changes = PlainText.Count(summary.Changes, "change", "changes");
        var problems = PlainText.Count(summary.Problems, "problem", "problems");
        return $"{PlainText.Count(summary.Total, "entry", "entries")}: {signIns}, {changes}, {problems}.";
    }

    private static string Title(string text) => $"""<h2 style="margin:22px 0 4px;font-size:15px;color:#111">{text}</h2>""";

    private static string Totals(ActivitySummary summary)
    {
        var cells = Numbers(summary).Select(number =>
        {
            var red = number is { Label: "Problems", Value: > 0 } ? Red : "";
            return $"""
                <td style="padding:8px 14px;border:1px solid #C9CCD6">
                  <div style="color:#5B6070;font-size:12px">{number.Label}</div>
                  <div style="font-size:22px;font-weight:700{red}">{Number(number.Value)}</div>
                </td>
                """;
        });
        return $"""<table style="border-collapse:collapse;margin:4px 0 6px"><tr>{string.Concat(cells)}</tr></table>""";
    }

    // the last column goes red when lastIsProblems and it isn't 0
    private static string Table(string[] headings, IEnumerable<string[]> rows, bool lastIsProblems)
    {
        var top = headings.Select(heading => $"""<th style="{Heading}">{heading}</th>""");
        var lines = rows.Select(row =>
        {
            var isRed = lastIsProblems && row[^1] != "0";
            var cells = row.Select((value, i) =>
            {
                var red = isRed && i == row.Length - 1 ? $"{Red};font-weight:700" : "";
                return $"""<td style="{Cell}{red}">{Text(value)}</td>""";
            });
            return $"<tr>{string.Concat(cells)}</tr>\n";
        });

        return $"""
            <table style="width:100%;border-collapse:collapse;margin:6px 0 4px">
              <tr>{string.Concat(top)}</tr>
              {string.Concat(lines)}
            </table>
            """;
    }

    private static string UserTable(ActivitySummary summary)
    {
        if (summary.Users.Count == 0)
        {
            return "<p>No entries.</p>";
        }

        var rows = summary.Users.Select(user => new[]
        {
            PersonName.Shown(user.Name),
            Number(user.Entries),
            Number(user.SignIns),
            Number(user.Changes),
            Number(user.Problems),
        });
        return Table(["User", "Entries", "Sign-ins", "Changes", "Problems"], rows, lastIsProblems: true);
    }

    private static string AreaTable(ActivitySummary summary)
    {
        if (summary.Areas.Count == 0)
        {
            return "<p>No entries.</p>";
        }

        var rows = summary.Areas.Select(area => new[] { area.Name, Number(area.Entries), Number(area.Problems) });
        return Table(["Area", "Entries", "Problems"], rows, lastIsProblems: true);
    }

    private static string ProblemTable(IReadOnlyList<ActivityEntry> entries, int total, TimeZoneInfo zone)
    {
        if (total == 0)
        {
            return """<p style="margin:4px 0">None.</p>""";
        }

        var newest = entries.Where(entry => entry.IsProblem).Take(MaxProblems).ToList();
        var rows = newest.Select(entry => new[]
        {
            zone.ToLocal(entry.At).ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture),
            PersonName.Shown(entry.By),
            entry.Title,
            entry.Result == "warning" ? "Warning" : "Failed",
            entry.Detail ?? "",
        });

        var table = Table(["When", "User", "Activity", "Result", "Details"], rows, lastIsProblems: false);
        if (total == newest.Count)
        {
            return table;
        }

        var shown = $"The newest {newest.Count} of {Number(total)} are shown. The rest are in the attached file.";
        return $"""{table}<p style="margin:4px 0 0;color:#5B6070;font-size:12px">{shown}</p>""";
    }

    private static string Footer(int attached, int total)
    {
        var file = attached < total
            ? $"The attached CSV file has the newest {Number(attached)} of {Number(total)} entries. Export the rest from Activity."
            : "Every entry is in the attached CSV file.";
        var where = $"To change this report, go to Settings &gt; Reports in {Text(Product.Title)}.";

        return $"""
            <p style="margin:22px 0 4px;color:#5B6070;font-size:12px">{file} Times are in the server's time zone. {where}</p>
            <p style="margin:0;color:#8A8FA8;font-size:12px">Sent by {Text(Product.Lab)}.</p>
            """;
    }
}
