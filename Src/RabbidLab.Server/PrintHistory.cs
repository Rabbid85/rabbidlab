using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace RabbidLab.Server;

/// <summary>a finished job. Record is its number in the server's log, 0 when we cancelled it</summary>
public sealed record PrintedJob(
    DateTime At,
    string Server,
    string Printer,
    string Document,
    string? Owner,
    string? Computer,
    int Pages,
    string Result,
    long Record = 0);

/// <summary>how far we got in a print server's log</summary>
public sealed class PrintLogState
{
    public long Last { get; set; }
    public string? Problem { get; set; }
    public DateTime? At { get; set; }
}

public sealed class PrintHistoryFile
{
    /// <summary>days</summary>
    public int Keep { get; set; } = PrintHistory.KeepDefault;
    public Dictionary<string, PrintLogState> Servers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>what was printed, from the print servers' own logs. One line per job in print-history.jsonl</summary>
public sealed class PrintHistory(
    IPrintLog printLog,
    PrintServers servers,
    IServiceLogin service,
    DataFolder folder,
    TimeProvider clock,
    ILogger<PrintHistory> log)
{
    public const int KeepDefault = 30;
    public static readonly int[] KeepChoices = [5, 15, 30, 60, 90];

    private const int MostAtOnce = 2000;

    // reads the whole file, so not every three minutes
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    private readonly JsonFile<PrintHistoryFile> state = folder.Json<PrintHistoryFile>("print-history.json", JsonStyle.Indented);
    private readonly string jobsFile = Path.Combine(folder.Path, "print-history.jsonl");
    private readonly Lock jobsGate = new();
    private DateTime lastPrune;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public PrintHistoryFile State()
    {
        lock (state.Gate)
        {
            var saved = state.Read();
            return new PrintHistoryFile
            {
                Keep = saved.Keep,
                Servers = new(saved.Servers, StringComparer.OrdinalIgnoreCase),
            };
        }
    }

    public void SetKeep(int days)
    {
        lock (state.Gate)
        {
            var saved = state.Read();
            saved.Keep = days;
            state.Save(saved);
        }
        Prune(days);
    }

    /// <summary>newest first. No printer means all of them</summary>
    public List<PrintedJob> Jobs(SharedPrinter? printer)
    {
        lock (jobsGate)
        {
            if (!File.Exists(jobsFile))
            {
                return [];
            }

            return [.. File.ReadLines(jobsFile)
                .Select(ReadLine)
                .OfType<PrintedJob>()
                .Where(job => printer is null || IsFrom(job, printer))
                .OrderByDescending(job => job.At)];
        }
    }

    public void Add(IEnumerable<PrintedJob> jobs)
    {
        lock (jobsGate)
        {
            File.AppendAllLines(jobsFile, jobs.Select(job => JsonSerializer.Serialize(job, JsonStyle.Compact)));
        }
    }

    /// <summary>takes what's new in every server's log, and says how many that were</summary>
    public async Task<int> Collect(CancellationToken stop)
    {
        var known = servers.Known().Servers;
        if (known.Count == 0 || service.Login() is not { } login)
        {
            return 0;
        }

        var added = 0;
        foreach (var server in known)
        {
            stop.ThrowIfCancellationRequested();
            added += await Collect(server, login, stop);
        }

        if (Now - lastPrune >= PruneEvery)
        {
            Prune(State().Keep);
        }
        return added;
    }

    private async Task<int> Collect(PrintServerSeen server, (string Username, string Password) login, CancellationToken stop)
    {
        var saved = State();
        var last = saved.Servers.GetValueOrDefault(server.Host)?.Last ?? 0;
        try
        {
            var query = Query(last, saved.Keep);
            var events = await Task.Run(() => printLog.Read(server.Host, login, query, MostAtOnce), stop);
            var jobs = events.Select(xml => Parse(xml, server.Server)).OfType<PrintedJob>().ToList();
            Add(jobs);
            SaveState(server, new PrintLogState { Last = jobs.Select(job => job.Record).DefaultIfEmpty(last).Max(), At = Now });
            return jobs.Count;
        }
        catch (PrintLogProblem e)
        {
            SaveState(server, new PrintLogState { Last = last, Problem = e.Message, At = Now });
            log.LogInformation("The print history on {Server} could not be read: {Why}", server.Server, e.Message);
            return 0;
        }
    }

    // 307 is Document printed. The first time only as far back as we keep
    private static string Query(long last, int days)
    {
        if (last > 0)
        {
            return $"*[System[(EventID=307) and (EventRecordID > {last})]]";
        }

        var oldest = (long) TimeSpan.FromDays(days).TotalMilliseconds;
        return $"*[System[(EventID=307) and TimeCreated[timediff(@SystemTime) <= {oldest}]]]";
    }

    private void SaveState(PrintServerSeen server, PrintLogState next)
    {
        lock (state.Gate)
        {
            var saved = state.Read();
            saved.Servers[server.Host] = next;
            state.Save(saved);
        }
    }

    private void Prune(int days)
    {
        lastPrune = Now;
        lock (jobsGate)
        {
            if (!File.Exists(jobsFile))
            {
                return;
            }

            var lines = File.ReadAllLines(jobsFile);
            var kept = lines.Where(line => ReadLine(line)?.At >= Now.AddDays(-days)).ToList();
            if (kept.Count != lines.Length)
            {
                File.WriteAllLines(jobsFile, kept);
            }
        }
    }

    /// <summary>Param2 is the document, 3 the owner, 4 the computer, 5 the printer and 8 the pages</summary>
    public static PrintedJob? Parse(string xml, string server)
    {
        XElement root;
        try
        {
            root = XDocument.Parse(xml).Root!;
        }
        catch (XmlException)
        {
            return null;
        }

        XElement? Find(string name) => root.Descendants().FirstOrDefault(element => element.Name.LocalName == name);
        const DateTimeStyles utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        var time = Find("TimeCreated")?.Attribute("SystemTime")?.Value;
        if (!DateTime.TryParse(time, CultureInfo.InvariantCulture, utc, out var at))
        {
            return null;
        }

        _ = long.TryParse(Find("EventRecordID")?.Value, out var record);
        _ = int.TryParse(Find("Param8")?.Value, out var pages);
        return new PrintedJob(
            at,
            server,
            Find("Param5")?.Value ?? "",
            Find("Param2")?.Value ?? "",
            Find("Param3")?.Value,
            Find("Param4")?.Value.TrimStart('\\'),
            pages,
            "Printed",
            record);
    }

    private static bool IsFrom(PrintedJob job, SharedPrinter printer) =>
        string.Equals(job.Server, printer.Server, StringComparison.OrdinalIgnoreCase)
        && string.Equals(job.Printer, printer.Name, StringComparison.OrdinalIgnoreCase);

    // half a line if the server died while writing
    private static PrintedJob? ReadLine(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<PrintedJob>(line, JsonStyle.Compact);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class PrintHistoryWorker(PrintHistory history, TimeProvider clock, ILogger<PrintHistoryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(3), clock, stop);
            try
            {
                await history.Collect(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "The print history could not be read");
            }
        }
    }
}
