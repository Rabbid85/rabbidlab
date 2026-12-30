using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>one row under Devices, Printers. Published is in AD, Found is listed by its server</summary>
public sealed record ListedPrinter(
    string Name,
    string? Server,
    string? Share,
    string? Driver,
    string? Location,
    string? Description,
    string? Port,
    bool Published,
    bool Found,
    string? Ip,
    string? Status,
    int? Jobs,
    List<string> Problems);

public sealed partial class PrintServers
{
    private const uint WorkOffline = 0x400;

    // worst first, a queue can have several of these at once
    private static readonly (uint Bit, string Text)[] QueueProblems =
    [
        (0x80, "Offline"),
        (0x2, "Error"),
        (0x8, "Paper jam"),
        (0x10, "Out of paper"),
        (0x40000, "Out of toner"),
        (0x400000, "Door open"),
        (0x100000, "User intervention required"),
        (0x1, "Paused"),
        (0x1000, "Not available"),
        (0x40, "Paper problem"),
        (0x800, "Output bin full"),
        (0x200000, "Out of memory"),
        (0x20000, "Toner low"),
    ];

    /// <summary>AD's printers and the servers' own lists as one. Same server and share name is the same printer</summary>
    public static List<ListedPrinter> Together(IEnumerable<AdPrinter> published, PrintScan scan)
    {
        var inDirectory = published.ToList();
        var rows = RowsFound(scan.Printers);
        foreach (var printer in inDirectory)
        {
            AddPublished(rows, printer, scan.Answered);
        }

        // a server with some printers in AD means to have them there
        var publishing = inDirectory.Select(printer => ShortName(printer.Server))
            .Concat(scan.Printers.Where(printer => printer.Published).Select(printer => printer.Server))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Values.Where(row => row.Found && !row.Published && publishing.Contains(row.Server ?? "")))
        {
            row.Problems.Add("Shared but not published in Active Directory, so it does not appear when users search for printers.");
        }

        return rows.Values
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Server, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>standard ports have the printer's address in their name: IP_10.1.2.30, 10.1.2.30_1</summary>
    public static string? IpIn(string? port)
    {
        var match = Ipv4().Match(port ?? "");
        if (!match.Success)
        {
            return null;
        }

        var numbers = match.Groups.Values.Skip(1).Select(group => int.Parse(group.Value, CultureInfo.InvariantCulture)).ToList();
        return numbers.All(number => number <= 255) ? string.Join('.', numbers) : null;
    }

    /// <summary>what's wrong with a queue, null when it's fine or just busy</summary>
    public static string? QueueStatus(uint status, uint attributes)
    {
        if ((attributes & WorkOffline) != 0)
        {
            return "Offline (Use Printer Offline is on)";
        }

        return QueueProblems.FirstOrDefault(problem => (status & problem.Bit) != 0).Text;
    }

    [GeneratedRegex(@"(?<!\d)(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?!\d)")]
    private static partial Regex Ipv4();

    private static Dictionary<string, ListedPrinter> RowsFound(List<SharedPrinter> printers)
    {
        var rows = new Dictionary<string, ListedPrinter>();
        var byIp = new Dictionary<string, SharedPrinter>(StringComparer.OrdinalIgnoreCase);
        foreach (var printer in printers)
        {
            var problems = new List<string>();
            if (!string.IsNullOrEmpty(printer.Status))
            {
                problems.Add($"The queue reports: {printer.Status}.");
            }

            if (!string.IsNullOrEmpty(printer.Ip) && !byIp.TryAdd(printer.Ip, printer))
            {
                var other = byIp[printer.Ip];
                problems.Add($"Same IP address as {other.Name} on {other.Server}. This is likely one printer shared twice.");
            }

            rows[KeyOf(printer.Server, printer.Share, printer.Name)] = new ListedPrinter(
                printer.Name,
                printer.Server,
                printer.Share,
                printer.Driver,
                printer.Location,
                printer.Description,
                printer.Port,
                printer.Published,
                Found: true,
                printer.Ip,
                printer.Status,
                printer.Jobs,
                problems);
        }

        return rows;
    }

    private static void AddPublished(Dictionary<string, ListedPrinter> rows, AdPrinter printer, HashSet<string> answered)
    {
        var key = KeyOf(printer.Server, printer.Share, printer.Name);
        if (rows.TryGetValue(key, out var found))
        {
            rows[key] = found with
            {
                Driver = FirstFilled(found.Driver, printer.Driver),
                Location = FirstFilled(found.Location, printer.Location),
                Description = FirstFilled(found.Description, printer.Description),
                Port = FirstFilled(found.Port, printer.Port),
                Published = true,
            };
            return;
        }

        // only a server that answered proves the printer is gone
        var server = ShortName(printer.Server);
        List<string> problems = answered.Contains(server)
            ? [$"Published in Active Directory, but {server} no longer shares it. The directory listing is stale."]
            : [];
        rows[key] = new ListedPrinter(
            printer.Name,
            printer.Server,
            printer.Share,
            printer.Driver,
            printer.Location,
            printer.Description,
            printer.Port,
            Published: true,
            Found: false,
            IpIn(printer.Port),
            Status: null,
            Jobs: null,
            problems);
    }

    private static string KeyOf(string? server, string? share, string name)
    {
        var shareName = string.IsNullOrEmpty(share) ? name : share[(share.LastIndexOf('\\') + 1)..];
        return $"{ShortName(server)}\\{shareName}".ToUpperInvariant();
    }

    private static string ShortName(string? server) => (server ?? "").Split('.')[0];

    private static string? FirstFilled(string? first, string? second) => string.IsNullOrEmpty(first) ? second : first;
}
