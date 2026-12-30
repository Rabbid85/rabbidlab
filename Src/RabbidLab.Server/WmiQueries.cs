using System.Globalization;

namespace RabbidLab.Server;

/// <summary>
/// msWMI-Parm2, where a WMI filter keeps its queries: 1;3;10;66;WQL;root\CIMv2;SELECT ...;
/// How many, then three lengths and three texts for each
/// </summary>
public static class WmiQueries
{
    public const string DefaultSpace = @"root\CIMv2";

    private const string DateFormat = "yyyyMMddHHmmss";

    /// <summary>stops at the first one it can't read</summary>
    public static List<(string Space, string Query)> Parse(string? parm2)
    {
        var queries = new List<(string, string)>();
        var reader = new Reader(parm2 ?? "");
        var count = reader.Number() ?? 0;
        while (queries.Count < count && reader.Query() is { } query)
        {
            queries.Add(query);
        }

        return queries;
    }

    public static string Build(string space, string query) =>
        string.Create(CultureInfo.InvariantCulture, $"1;3;{space.Length};{query.Length};WQL;{space};{query};");

    /// <summary>WMI writes them like 20211125062907.000000-000</summary>
    public static DateTime? Date(string? value)
    {
        const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        return value is { Length: >= 14 }
            && DateTime.TryParseExact(value[..14], DateFormat, CultureInfo.InvariantCulture, Utc, out var date) ? date : null;
    }

    public static string Date(DateTime date) =>
        date.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture) + ".000000-000";

    // a query can hold a ; itself, so the texts go by their length
    private sealed class Reader(string text)
    {
        private int position;

        public int? Number()
        {
            var end = position < text.Length ? text.IndexOf(';', position) : -1;
            if (end < 0)
            {
                return null;
            }

            var field = text[position..end];
            position = end + 1;
            return int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        public (string Space, string Query)? Query()
        {
            if (Number() is not { } language || Number() is not { } space || Number() is not { } query)
            {
                return null;
            }

            return Text(language) is not null && Text(space) is { } spaceText && Text(query) is { } queryText
                ? (spaceText, queryText)
                : null;
        }

        private string? Text(int length)
        {
            if (length > text.Length - position)
            {
                return null;
            }

            var found = text.Substring(position, length);
            position += length + 1; // and its ;
            return found;
        }
    }
}
