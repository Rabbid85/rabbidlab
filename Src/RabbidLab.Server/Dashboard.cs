using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>The parts on an Overview and where: at the left, in the middle and at the right, by name from the top down. None of the three is the page's own layout.</summary>
public class DashboardLayout
{
    public List<string>? Left { get; set; }
    public List<string>? Mid { get; set; }
    public List<string>? Right { get; set; }
}

/// <summary>Someone's own Overview, their note, and the dashboard they chose to see.</summary>
public sealed class Dashboard : DashboardLayout
{
    public string? Note { get; set; }
    public string? Shown { get; set; }
}

/// <summary>A dashboard with a name. Only the person who made it changes it; the others can choose it when it is open to everyone.</summary>
public sealed class NamedDashboard : DashboardLayout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Owner { get; set; } = "";
    public string By { get; set; } = "";
    public bool Open { get; set; }
}

public sealed class DashboardsFile
{
    /// <summary>By person, and by role for the one an administrator made for it (UserKeys.PersonOf).</summary>
    public Dictionary<string, Dashboard> People { get; set; } = [];
    public List<NamedDashboard> Named { get; set; } = [];
}

/// <summary>Id: which one is saved. None is your own, "new" makes one with a name.</summary>
public sealed record DashboardForm(List<string>? Left, List<string>? Mid, List<string>? Right, string? Id = null, string? Name = null, bool Open = false, string? Shown = null);

public sealed record DashboardNoteForm(string? Text);

public sealed record DashboardShownForm(string? Id);

/// <summary>Whose dashboards are asked for: their key and name, their roles from the highest down, and whether it is a preview.</summary>
public sealed record DashboardViewer(string Key, string Name, IReadOnlyList<(string Id, string Name)> Roles, bool Preview)
{
    public bool IsRole => Key.StartsWith("role:", StringComparison.Ordinal);
}

/// <summary>The dashboards of Overview (dashboards.json): each person's own, the ones with a name, and the ones made for a role. The page knows what each part shows.</summary>
public sealed class Dashboards(DataFolder folder, Roles roles)
{
    /// <summary>Every page of the sidebar with its parts, by name. A page without one fails the tests.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Pages = new Dictionary<string, string[]>
    {
        ["overview"] = ["needs", "news", "note"],
        ["links"] = ["links", "certs"],
        ["sensors"] = ["sensors", "servers"],
        ["seats"] = ["pcs", "sessions", "software", "printers", "devpol", "gplocal", "admins", "wmi", "asks"],
        ["imaging"] = ["imaging"],
        ["network"] = ["net"],
        ["ad"] = ["people", "dirfind", "adgroups", "stale", "org", "attrs", "audit", "recycle"],
        ["gpo"] = ["gpo"],
        ["domain"] = ["domain"],
        ["sync"] = ["sync"],
        ["entra"] = ["entra"],
        ["exchange"] = ["exchange"],
        ["m365"] = ["m365"],
        ["azure"] = ["azure"],
        ["apps"] = ["apps"],
        ["bots"] = ["bots"],
        ["alerts"] = ["alerts"],
        ["queue"] = ["queue", "run"],
        ["jobs"] = ["jobs", "next"],
        ["workflows"] = ["flows"],
        ["scripts"] = ["scripts"],
        ["wiki"] = ["wiki"],
        ["settings"] = ["updates", "roles", "signins", "reports"],
    };
    public static readonly IReadOnlySet<string> Parts = Pages.Values.SelectMany(p => p).ToHashSet();
    public const int LongestNote = 5000;
    public const int LongestName = 40;
    public const int MostNamed = 20;
    private const string Own = "me";
    private const string New = "new";
    private const string Missing = "Dashboard not found. It may have been deleted.";
    private readonly JsonFile<DashboardsFile> file = folder.Json<DashboardsFile>("dashboards.json", new(System.Text.Json.JsonSerializerDefaults.Web));

    /// <summary>Every dashboard this person can choose, and which one Overview shows: the one they chose, else their own once they arranged it, else the one made for their role.</summary>
    public object Of(DashboardViewer who)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var mine = f.People.GetValueOrDefault(who.Key);
            var known = roles.Known();
            // The one an administrator made for each of their roles. A role's own preview has it as the one to change.
            var made = who.IsRole ? [] : who.Roles.Select(r => (r.Name, Key: $"role:{r.Id}", Board: f.People.GetValueOrDefault($"role:{r.Id}"))).Where(r => r.Board?.Mid is not null).ToList();
            List<object> boards = [new { id = Own, name = who.IsRole ? who.Name : null, kind = who.IsRole ? "role" : "own", edit = true, layout = Said(mine) }];
            boards.AddRange(made.Select(r => new { id = r.Key, name = r.Name, kind = "role", edit = false, layout = Said(r.Board) }));
            var named = f.Named.Where(d => d.Owner == who.Key || (d.Open && known.Contains(d.Owner))).OrderBy(d => d.Owner != who.Key).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
            boards.AddRange(named.Select(d => new { id = d.Id, name = d.Name, kind = "named", edit = d.Owner == who.Key, by = d.By, open = d.Open, layout = Said(d) }));
            var chosen = mine?.Shown is { } s && (s == Own || made.Any(r => r.Key == s) || named.Any(d => d.Id == s)) ? s : null;
            return new { boards, shown = chosen ?? (mine?.Mid is null && made.Count > 0 ? made[0].Key : Own), note = who.Preview ? null : mine?.Note ?? "" };
        }
    }

    /// <summary>Saves where each part is on their own dashboard or on one they made, or makes a new one. Returns its id.</summary>
    public string Save(DashboardViewer who, DashboardForm form)
    {
        List<string> all = [.. form.Left ?? [], .. form.Mid ?? [], .. form.Right ?? []];
        if (all.Any(p => p is null || !Parts.Contains(p)) || all.Distinct().Count() != all.Count)
        {
            throw new ToolProblem("Overview cannot be arranged that way. Refresh the page and try again.");
        }
        if (form.Id is null or Own)
        {
            Change(who.Key, d => Put(d, form));
            return Own;
        }
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > LongestName || name.Any(char.IsControl))
        {
            throw new ToolProblem($"Enter a name of up to {LongestName} characters.");
        }
        return Named(f =>
        {
            var mine = f.Named.Where(d => d.Owner == who.Key).ToList();
            if (mine.Any(d => d.Id != form.Id && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ToolProblem($"A dashboard named {name} already exists.");
            }
            NamedDashboard next = new() { Id = form.Id, Name = name, Owner = who.Key, By = who.Name, Open = form.Open };
            if (form.Id != New)
            {
                if (mine.All(d => d.Id != form.Id))
                {
                    throw new ToolProblem(Missing);
                }
            }
            else if (who.IsRole || mine.Count >= MostNamed)
            {
                throw new ToolProblem(who.IsRole ? "A role has one dashboard." : $"You can have up to {MostNamed} dashboards.");
            }
            else
            {
                next.Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
            }
            Put(next, form);
            f.Named = [.. f.Named.Where(d => d.Id != next.Id), next];
            return next.Id;
        });
    }

    /// <summary>Deletes one they made. Whoever had chosen it is back on their own.</summary>
    public string Delete(DashboardViewer who, string id) => Named(f =>
    {
        var gone = f.Named.FirstOrDefault(d => d.Id == id && d.Owner == who.Key) ?? throw new ToolProblem(Missing);
        f.Named = [.. f.Named.Where(d => d != gone)];
        return gone.Name;
    });

    public void Choose(string person, string? id) => Change(person, d => d.Shown = id is { Length: > 0 and <= 80 } ? id : null);

    /// <summary>Puts a layout on someone's own dashboard and shows them that one. Returns what they had, to put back.</summary>
    public object Copy(DashboardViewer me, DashboardForm form)
    {
        lock (file.Gate)
        {
            var had = file.Read().People.GetValueOrDefault(me.Key);
            Save(me, form with { Id = null });
            Choose(me.Key, form.Shown ?? Own);
            return new { left = had?.Left, mid = had?.Mid, right = had?.Right, shown = had?.Shown ?? "" };
        }
    }

    public void Write(string person, string? note)
    {
        if ((note ?? "").Length > LongestNote)
        {
            throw new ToolProblem($"A note can have up to {LongestNote} characters.");
        }
        Change(person, d => d.Note = Words.Blank(note));
    }

    private static void Put(DashboardLayout d, DashboardForm form) =>
        (d.Left, d.Mid, d.Right) = form is { Left: null, Mid: null, Right: null } ? (null, null, null) : (form.Left ?? [], form.Mid ?? [], form.Right ?? []);

    private void Change(string person, Action<Dashboard> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var had = f.People.GetValueOrDefault(person);
            var mine = new Dashboard { Left = had?.Left, Mid = had?.Mid, Right = had?.Right, Note = had?.Note, Shown = had?.Shown };
            change(mine);
            file.Save(new() { People = new(f.People) { [person] = mine }, Named = f.Named });
        }
    }

    private string Named(Func<DashboardsFile, string> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            DashboardsFile next = new() { People = f.People, Named = f.Named };
            var said = change(next);
            file.Save(next);
            return said;
        }
    }

    private static object? Said(DashboardLayout? d) => d?.Mid is null ? null : new { left = d.Left ?? [], mid = d.Mid, right = d.Right ?? [] };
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

/// <summary>A help request on Overview: who asked, what for, and on which computer.</summary>
public sealed record HelpRow(string Client, string Computer, string? Person, string Text, bool Sent, DateTime At);

public static class DashboardApi
{
    private const int MostCertificates = 12;
    private const int MostRequests = 50;

    public static void MapDashboardApi(this WebApplication app)
    {
        // The dashboards Overview can show, which one it shows, and your note.
        app.MapGet("/api/me/dashboard", (HttpContext context, Dashboards boards) => Results.Ok(boards.Of(Viewer(context))));

        // Saves yours. In a preview it is the role's or the person's, which goes in the Activity log.
        app.MapPost("/api/me/dashboard", (DashboardForm form, HttpContext context, Dashboards boards, ActivityLog log) => Change(context, () =>
        {
            var who = Viewer(context);
            var id = boards.Save(who, form);
            if (who.Preview)
            {
                log.Record(context, "access", "dashboard.change", who.IsRole ? $"Changed the dashboard of the role {who.Name}" : $"Changed a dashboard of {who.Name}");
            }
            return new { id };
        }));

        app.MapPost("/api/me/dashboard/shown", (DashboardShownForm form, HttpContext context, Dashboards boards) => Change(context, () =>
        {
            boards.Choose(Viewer(context).Key, form.Id);
            return new { };
        }));

        app.MapPost("/api/me/dashboard/{id}/delete", (string id, HttpContext context, Dashboards boards, ActivityLog log) => Change(context, () =>
        {
            var who = Viewer(context);
            var name = boards.Delete(who, id);
            if (who.Preview)
            {
                log.Record(context, "access", "dashboard.delete", $"Deleted the dashboard {name} of {who.Name}");
            }
            return new { };
        }));

        // What a preview shows, copied to the dashboard of the administrator who looks at it.
        app.MapPost("/api/me/dashboard/copy", (DashboardForm form, HttpContext context, Dashboards boards) => Change(context, () => boards.Copy(Me(context), form)));

        app.MapPost("/api/me/dashboard/note", (DashboardNoteForm form, HttpContext context, Dashboards boards) => Change(context, () =>
        {
            boards.Write(Viewer(context).Key, form.Text);
            return new { };
        }));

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

        // What people asked for from their computers in the last 30 days, on the computers this person sees. The activity log says which computers have any to read.
        app.MapGet("/api/dashboard/requests", (HttpContext context, Clients clients, DeviceActivity activity, ActivityLog log, TimeProvider clock) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            var now = clock.GetUtcNow().UtcDateTime;
            var since = now.AddDays(-30);
            var asked = log.Find(new ActivityFilter(null, null, "Help request from", since, false, 1000)).Entries.Where(e => e.Action == "client.help").Select(e => e.By).ToHashSet();
            return Results.Ok(clients.All().Where(c => asked.Contains($"The client on {c.Computer}") && c.Approved is not null && DeviceGroups.Sees(context, c))
                .SelectMany(c => activity.Read(c.Id, since, now).Where(e => e.Kind == DeviceActivity.Help)
                    .Select(e => new HelpRow(c.Id, c.Computer, e.By, e.Detail ?? e.Title, e.Tone != "bad", e.At)))
                .OrderByDescending(r => r.At).Take(MostRequests));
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

    // Whose Overview this is: the person asking, or whom they preview as.
    private static DashboardViewer Viewer(HttpContext context)
    {
        var (who, roles) = (Who.Of(context.User), context.RequestServices.GetRequiredService<Roles>());
        return who.As is { } seen ? new(UserKeys.PersonOf(who), roles.NameOf(seen).Name, Of(roles, who), true) : Me(context);
    }

    private static DashboardViewer Me(HttpContext context)
    {
        var me = Who.Self(context.User);
        return new(UserKeys.PersonOf(me), context.User.FindFirst("name")?.Value is { Length: > 0 } name ? name : me.Username, Of(context.RequestServices.GetRequiredService<Roles>(), me), false);
    }

    private static List<(string, string)> Of(Roles roles, Who who) => [.. roles.Of(who).Select(r => (r.Id, r.Name))];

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
