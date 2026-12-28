using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>What someone has on Overview and where: the parts at the left, in the middle and at the right, by name from the top down, and their note.</summary>
public sealed class Dashboard
{
    public List<string>? Left { get; set; }
    public List<string>? Mid { get; set; }
    public List<string>? Right { get; set; }
    public string? Note { get; set; }
}

public sealed class DashboardsFile
{
    /// <summary>By person (UserKeys.PersonOf).</summary>
    public Dictionary<string, Dashboard> People { get; set; } = [];
}

public sealed record DashboardForm(List<string>? Left, List<string>? Mid, List<string>? Right);

public sealed record DashboardNoteForm(string? Text);

/// <summary>Each person's own Overview (dashboards.json), so it follows them to any browser. None stored = the page's own layout. The page knows what each part shows.</summary>
public sealed class Dashboards(DataFolder folder)
{
    public static readonly IReadOnlySet<string> Parts = new HashSet<string> { "pcs", "needs", "run", "news", "servers", "next", "people", "links", "certs", "note" };
    public const int LongestNote = 5000;
    private readonly JsonFile<DashboardsFile> file = folder.Json<DashboardsFile>("dashboards.json", new(System.Text.Json.JsonSerializerDefaults.Web));

    public object Of(string person)
    {
        lock (file.Gate)
        {
            return Said(file.Read().People.GetValueOrDefault(person));
        }
    }

    /// <summary>Keeps where each part is. A part can be in one place only.</summary>
    public object Arrange(string person, DashboardForm form)
    {
        List<string> all = [.. form.Left ?? [], .. form.Mid ?? [], .. form.Right ?? []];
        if (all.Any(p => p is null || !Parts.Contains(p)) || all.Distinct().Count() != all.Count)
        {
            throw new ToolProblem("Overview cannot be arranged that way. Refresh the page and try again.");
        }
        return Change(person, d => (d.Left, d.Mid, d.Right) = (form.Left ?? [], form.Mid ?? [], form.Right ?? []));
    }

    public object Write(string person, string? note) => (note ?? "").Length > LongestNote ? throw new ToolProblem($"A note can have up to {LongestNote} characters.")
        : Change(person, d => d.Note = Words.Blank(note));

    private object Change(string person, Action<Dashboard> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var had = f.People.GetValueOrDefault(person);
            var mine = new Dashboard { Left = had?.Left, Mid = had?.Mid, Right = had?.Right, Note = had?.Note };
            change(mine);
            f.People = new(f.People) { [person] = mine };
            file.Save(f);
            return Said(mine);
        }
    }

    private static object Said(Dashboard? d) => new { layout = d?.Mid is null ? null : new { left = d.Left ?? [], mid = d.Mid, right = d.Right ?? [] }, note = d?.Note ?? "" };
}

/// <summary>How busy a server is, in percent. Null when it hasn't said.</summary>
public sealed record ServerLoad(int? Cpu, int? Memory);

/// <summary>Processor and memory of the servers while someone has them on Overview, asked of their clients. Read once for everyone who looks, and kept in memory only.</summary>
public sealed class ServerLoads(ClientCommands commands)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Old = TimeSpan.FromMinutes(2); // past this a reading says nothing about now
    private readonly ConcurrentDictionary<string, Server> servers = [];

    private sealed class Server
    {
        public Task Reading = Task.CompletedTask;
        public long Read;
        public int Cores;
        public (long At, double Idle)? Last;
        public ServerLoad? Load;
    }

    /// <summary>The last reading of a server, or null when there is none from the last minutes.</summary>
    public ServerLoad? Of(string id) => servers.TryGetValue(id, out var s) && s.Load is { } load && Stopwatch.GetElapsedTime(s.Read) < Old ? load : null;

    /// <summary>Reads the ones that weren't read just now. Waits a moment for the answers; what comes later is there the next time.</summary>
    public async Task Refresh(IEnumerable<Client> clients, TimeSpan wait)
    {
        List<Task> reading = [];
        foreach (var c in clients)
        {
            if (!commands.Listening(c.Id) || !Version.TryParse(c.Version, out var v) || v < DevicesApi.WmiFrom)
            {
                continue;
            }
            var s = servers.GetOrAdd(c.Id, _ => new());
            lock (s)
            {
                if (s.Reading.IsCompleted && (s.Load is null || Stopwatch.GetElapsedTime(s.Read) > Fresh))
                {
                    s.Reading = Read(c.Id, s);
                }
                reading.Add(s.Reading);
            }
        }
        await Task.WhenAny(Task.WhenAll(reading), Task.Delay(wait));
    }

    // Windows' own processor counters can take minutes to answer the first time, so this goes by how long the processor sat idle between two readings.
    private async Task Read(string id, Server s)
    {
        if (s.Cores == 0)
        {
            s.Cores = (int) (await Ask(id, "SELECT NumberOfLogicalProcessors FROM Win32_ComputerSystem", "NumberOfLogicalProcessors") ?? [0])[0];
        }
        if (s.Last is not { } last || Stopwatch.GetElapsedTime(last.At) > Old)
        {
            s.Last = await Idle(id);
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        var now = await Idle(id);
        var memory = await Ask(id, "SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem", "TotalVisibleMemorySize", "FreePhysicalMemory");
        s.Load = new(Busy(s.Last, now, s.Cores), memory is [> 0, _] ? Percent(1 - memory[1] / memory[0]) : null);
        s.Last = now ?? s.Last;
        s.Read = Stopwatch.GetTimestamp();
    }

    /// <summary>The share of the time between two readings that the processor worked. Idle is in 100 nanoseconds, over every core.</summary>
    public static int? Busy((long At, double Idle)? from, (long At, double Idle)? to, int cores) =>
        from is { } a && to is { } b && cores > 0 && b.At > a.At ? Percent(1 - (b.Idle - a.Idle) / (Stopwatch.GetElapsedTime(a.At, b.At).Ticks * (double) cores)) : null;

    private static int Percent(double share) => (int) Math.Round(Math.Clamp(share, 0, 1) * 100);

    private async Task<(long, double)?> Idle(string id) =>
        await Ask(id, "SELECT KernelModeTime FROM Win32_Process WHERE ProcessId = 0", "KernelModeTime") is { } idle ? (Stopwatch.GetTimestamp(), idle[0]) : null;

    private async Task<double[]?> Ask(string id, string query, params string[] columns)
    {
        var answer = await commands.Send(id, new AccountOrder { Action = AccountOrder.Wmi, Space = WmiAsk.DefaultSpace, Query = query }, CancellationToken.None);
        if (answer is not { Ok: true, Rows: [var row, ..], Columns: { } named })
        {
            return null;
        }
        var values = columns.Select(c => named.FindIndex(n => n.Equals(c, StringComparison.OrdinalIgnoreCase)))
            .Select(i => i >= 0 && i < row.Count && double.TryParse(row[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : (double?) null).ToList();
        return values.Contains(null) ? null : [.. values.OfType<double>()];
    }
}

/// <summary>A certificate on Overview: whose it is, who issued it, and in how many days it runs out (below 0 once it has).</summary>
public sealed record CertificateRow(string Name, string By, int Days);

public static class DashboardApi
{
    private const int MostCertificates = 12;

    public static void MapDashboardApi(this WebApplication app)
    {
        // Your own Overview: what is on it, where, and your note. Only for you, and not logged.
        app.MapGet("/api/me/dashboard", (HttpContext context, Dashboards boards) => Results.Ok(boards.Of(Person(context))));

        app.MapPost("/api/me/dashboard", (DashboardForm form, HttpContext context, Dashboards boards) => Change(context, () => boards.Arrange(Person(context), form)));

        app.MapPost("/api/me/dashboard/note", (DashboardNoteForm form, HttpContext context, Dashboards boards) => Change(context, () => boards.Write(Person(context), form.Text)));

        // The processor and memory of the servers this person sees.
        app.MapGet("/api/dashboard/servers", async (HttpContext context, Clients clients, ServerLoads loads) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            var mine = clients.All().Where(c => c.Approved is not null && c.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true && DeviceGroups.Sees(context, c)).ToList();
            await loads.Refresh(mine, TimeSpan.FromSeconds(3));
            return Results.Ok(mine.Select(c => new { id = c.Id, load = loads.Of(c.Id) }).Where(x => x.load is not null).ToDictionary(x => x.id, x => x.load));
        });

        // The certificates of the links and sensors this person sees, the ones that run out first.
        app.MapGet("/api/dashboard/certificates", async (HttpContext context, Links links, Sensors sensors, TimeProvider clock) =>
        {
            var (seesLinks, seesSensors) = (Access.Can(context, Permissions.LinksView), Access.Can(context, Permissions.SensorsView));
            if (!seesLinks && !seesSensors)
            {
                return Access.NotAllowed();
            }
            var now = clock.GetUtcNow().UtcDateTime;
            List<(string Name, LinkCert? Cert)> found = [];
            if (seesLinks)
            {
                await links.States(context.RequestAborted, sensors.Has); // checks the ones that are due, which reads their certificates
                found.AddRange(LinksApi.SeenBy(context, links).Select(l => (Host(l.Url), SiteCerts.Of(l.Url, now))));
            }
            if (seesSensors)
            {
                found.AddRange(sensors.All().Where(s => s.Kind is "web" or "cert")
                    .Select(s => s.Kind == "web" ? (Host(s.Target), SiteCerts.Of(s.Target, now)) : (s.Target + (s.Port is null or 443 ? "" : $":{s.Port}"), SiteCerts.Of(s.Target, s.Port ?? 443, now))));
            }
            return Results.Ok(found.Where(f => f.Cert is not null).DistinctBy(f => f.Name, StringComparer.OrdinalIgnoreCase).OrderBy(f => f.Cert!.Days).Take(MostCertificates)
                .Select(f => new CertificateRow(f.Name, f.Cert!.Self ? "Self-signed" : f.Cert.By ?? "", f.Cert.Days)));
        });
    }

    private static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Authority : url;

    private static string Person(HttpContext context) => UserKeys.PersonOf(Who.Of(context.User));

    private static IResult Change(HttpContext context, Func<object> work)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }
        try
        {
            return Results.Ok(work());
        }
        catch (ToolProblem e)
        {
            return Results.BadRequest(new { error = e.Message });
        }
    }
}
