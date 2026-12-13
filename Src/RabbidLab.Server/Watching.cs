using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>One way a watched program is recognised: by what (WatchBy), and the value to look for.</summary>
public sealed class WatchMatch
{
    public string By { get; set; } = WatchBy.Name;
    public string Value { get; set; } = "";
}

/// <summary>What a client can recognise a program by. A program matches when any one of its ways does.</summary>
public static class WatchBy
{
    public const string Name = "name"; // the file's name on disk, with * and ?
    public const string Inside = "inside"; // the original name, internal name or product name stored in the file
    public const string Publisher = "publisher"; // who signed the file, or the company stored in it
    public const string Text = "text"; // text found anywhere inside the file
    public const string Hash = "hash"; // the file's SHA-256
    public const string Command = "cmd"; // text in the command line it was started with
    public const string Product = "product"; // its name under Installed apps

    public static readonly IReadOnlyDictionary<string, string> Words = new Dictionary<string, string>
    {
        [Name] = "File name", [Inside] = "Name stored in the file", [Publisher] = "Publisher", [Text] = "Text inside the file", [Hash] = "SHA-256 hash",
        [Command] = "Command line contains", [Product] = "Installed app name",
    };
}

/// <summary>A program the clients look for: how it is recognised, on which computers, when, and what the client does.</summary>
public sealed class WatchedProgram
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<WatchMatch> Matches { get; set; } = [];

    /// <summary>Only the computers in this group and the groups inside it; null for every computer.</summary>
    public string? Group { get; set; }

    /// <summary>From before groups: only the computers in this tier. Read once, when tiers become groups (Watching.TiersToGroups).</summary>
    public int? Tier { get; set; }

    /// <summary>Seen when it starts (or is already running), when it is installed, and when its file arrives.</summary>
    public bool Start { get; set; } = true;
    public bool Install { get; set; } = true;
    public bool Arrive { get; set; } = true;

    /// <summary>The client ends it as it starts.</summary>
    public bool End { get; set; }

    /// <summary>The client blocks the computer's network when this is seen starting or running (never on a DC or this server).</summary>
    public bool Block { get; set; }
    public bool On { get; set; } = true;

    /// <summary>builtin for the ones there to start with, each changed or deleted like any other.</summary>
    public string From { get; set; } = "new";
    public string By { get; set; } = "";
    public DateTime Changed { get; set; }
}

/// <summary>One time a client saw a watched program. Seen again the same way within two minutes, it is the same sighting.</summary>
public sealed class Sighting
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public DateTime Last { get; set; }
    public int Times { get; set; } = 1;
    public string Program { get; set; } = "";
    public string ProgramName { get; set; } = "";
    public string Client { get; set; } = "";
    public string Computer { get; set; } = "";
    public string? User { get; set; }

    /// <summary>started, running (it already was when the client began to look), installed or arrived.</summary>
    public string How { get; set; } = Watching.Started;
    public string? Path { get; set; }
    public string? Command { get; set; }
    public string? Hash { get; set; }

    /// <summary>Where a file that arrived came from, when Windows wrote it down (a download's address).</summary>
    public string? Source { get; set; }

    /// <summary>Which way matched, and its value.</summary>
    public string By { get; set; } = "";
    public string Value { get; set; } = "";
    public bool Ended { get; set; }

    /// <summary>Why it could not be ended, when it was meant to be.</summary>
    public string? EndProblem { get; set; }

    /// <summary>The client blocked the computer's network over it.</summary>
    public bool Blocked { get; set; }
}

public sealed class WatchFile
{
    public List<WatchedProgram> Programs { get; set; } = [];
    public List<Sighting> Seen { get; set; } = [];

    /// <summary>The programs there are to start with were added, once.</summary>
    public bool Seeded { get; set; }
}

public sealed record WatchForm(string? Id, string? Name, List<WatchMatch>? Matches, string? Group = null, bool? Start = null, bool? Install = null, bool? Arrive = null, bool? End = null, bool? On = null, bool? Block = null);

public sealed record WatchOnForm(bool On);

/// <summary>What a client sends when it sees one.</summary>
public sealed record SeenForm(string? Program, string? How, string? Path = null, string? User = null, string? Command = null, string? Hash = null, string? Source = null,
    string? By = null, string? Value = null, bool Ended = false, string? EndProblem = null, string? At = null, bool Blocked = false);

/// <summary>Watched programs (watch.json): what every client looks for, and each sighting. The list rides on the check-in. A sighting goes on the computer's activity and to the "A watched program is seen" alert.</summary>
public sealed partial class Watching
{
    public const string Event = "dev.program";

    /// <summary>The first client that looks for programs. An older one is not told to, and the page says how many are older.</summary>
    public const string Since = "1.1.505";
    public const string Started = "started";
    public const string Running = "running";
    public const string Installed = "installed";
    public const string Arrived = "arrived";
    public const int MaxPrograms = 200;
    public const int MaxMatches = 12;
    public const int MaxName = 60;
    public const int MaxValue = 200;
    public const int Kept = 2000; // sightings, the oldest go first
    public const int Days = 180;
    public static readonly TimeSpan Same = TimeSpan.FromMinutes(2);
    public const int MostAnHour = 20; // new sightings from one computer

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<WatchFile> file;
    private readonly TimeProvider clock;
    private readonly DeviceGroups groups;

    public Watching(DataFolder folder, TimeProvider clock, EventAlerts alerts, DeviceGroups groups)
    {
        file = folder.Json<WatchFile>("watch.json", Json);
        this.clock = clock;
        this.groups = groups;

        alerts.Programs = () => [.. All().Select(p => p.Name)];
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256();

    // Presets: three tools that pull passwords and tickets out of Windows. Any text the clients search for is stored reversed (B), so this exe and its installer never contain it. WatchingTests scans the built file for each.
    private List<WatchedProgram> Presets() =>
    [
        Preset("p-mimikatz", "Mimikatz", (WatchBy.Inside, "mimikatz*"), (WatchBy.Publisher, B("*iwiklitneg")), (WatchBy.Text, B("iwiklitneg")), (WatchBy.Text, B("aslrukes")),
            (WatchBy.Command, B("::aslrukes")), (WatchBy.Command, "lsadump::"), (WatchBy.Name, "mimikatz*.exe")),
        Preset("p-rubeus", "Rubeus", (WatchBy.Inside, "Rubeus*"), (WatchBy.Text, B("sdnammoC.suebuR")), (WatchBy.Command, "kerberoast"), (WatchBy.Command, "asreproast"), (WatchBy.Name, "rubeus*.exe")),
        // Its text is the name its own parts go by inside it, not its bare name, which any note about it holds.
        Preset("p-lazagne", "LaZagne", (WatchBy.Name, "lazagne*.exe"), (WatchBy.Text, B("serawtfos.engazal"))),
    ];

    private static string B(string backwards)
    {
        var letters = backwards.ToCharArray();
        Array.Reverse(letters);
        return new string(letters);
    }

    private WatchedProgram Preset(string id, string name, params (string By, string Value)[] matches) => new()
    {
        Id = id, Name = name, Matches = [.. matches.Select(m => new WatchMatch { By = m.By, Value = m.Value })], End = true, From = "builtin", By = Product.Title, Changed = Now,
    };

    // Under the lock: the file, with the starting programs added the first time.
    private WatchFile Read()
    {
        var f = file.Read();
        if (!f.Seeded)
        {
            f.Programs.InsertRange(0, Presets());
            f.Seeded = true;
            file.Save(f);
        }
        return f;
    }

    public List<WatchedProgram> All()
    {
        lock (file.Gate)
        {
            return [.. Read().Programs];
        }
    }

    public WatchedProgram? Find(string? id) => All().FirstOrDefault(p => p.Id == id);

    /// <summary>The sightings, newest first.</summary>
    public List<Sighting> Seen(int max = 500)
    {
        lock (file.Gate)
        {
            return [.. Read().Seen.OrderByDescending(s => s.Last).Take(max)];
        }
    }

    /// <summary>Why this way of recognising a program can't be kept, or null when it can.</summary>
    public static string? Problem(WatchMatch m)
    {
        var v = m.Value?.Trim() ?? "";
        if (!WatchBy.Words.ContainsKey(m.By))
        {
            return "Select how to match.";
        }
        if (v.Length == 0)
        {
            return "Enter a value for each match, or remove it.";
        }
        if (v.Length > MaxValue)
        {
            return $"A value can be up to {MaxValue} characters.";
        }
        // A match value must be specific enough: only wildcards or a few letters would match most things running. A file name is judged by what comes before its extension (*.exe is everything).
        var told = m.By == WatchBy.Name && v.LastIndexOf('.') is > 0 and var dot ? v[..dot] : v;
        var solid = told.Count(c => c is not ('*' or '?' or '.' or ' '));
        return m.By switch
        {
            WatchBy.Hash when !Sha256().IsMatch(v) => "A SHA-256 hash is 64 characters, 0 to 9 and A to F.",
            WatchBy.Name when v.IndexOfAny(['\\', '/', ':', '"', '<', '>', '|']) >= 0 => "Enter a file name without its folder, such as mimikatz*.exe.",
            WatchBy.Text when solid < 6 => "Enter at least 6 characters of text to look for inside a file.",
            WatchBy.Command when solid < 4 => "Enter at least 4 characters of the command line.",
            WatchBy.Name or WatchBy.Inside or WatchBy.Publisher or WatchBy.Product when solid < 3 => "Enter at least 3 characters besides * and ?.",
            _ => null,
        };
    }

    /// <summary>Adds a program (no id) or changes one; the program, or why not.</summary>
    public (WatchedProgram? Program, string? Problem) Save(WatchForm form, string by)
    {
        lock (file.Gate)
        {
            var f = Read();
            var adding = string.IsNullOrEmpty(form.Id);
            var p = adding ? new WatchedProgram { Id = NewId(), From = "new" } : f.Programs.FirstOrDefault(x => x.Id == form.Id);
            if (p is null)
            {
                return (null, "That program is no longer on the list.");
            }
            if (adding && f.Programs.Count >= MaxPrograms)
            {
                return (null, $"{Product.Title} watches up to {MaxPrograms} programs.");
            }
            var name = (form.Name ?? p.Name).Trim();
            if (name.Length is 0 or > MaxName)
            {
                return (null, name.Length == 0 ? "Enter a name." : $"A name can be up to {MaxName} characters.");
            }
            if (f.Programs.Any(x => x.Id != p.Id && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"{name} is already on the list.");
            }
            var matches = form.Matches is null ? p.Matches : [.. form.Matches.Select(m => new WatchMatch { By = m.By ?? "", Value = m.Value?.Trim() ?? "" })];
            if (matches.Count is 0 or > MaxMatches)
            {
                return (null, matches.Count == 0 ? "Add at least one way to match it." : $"A program can be matched up to {MaxMatches} ways.");
            }
            if (matches.Select(Problem).FirstOrDefault(x => x is not null) is { } bad)
            {
                return (null, bad);
            }
            if (form.Matches is not null && !string.IsNullOrEmpty(form.Group) && groups.Find(form.Group) is null)
            {
                return (null, "Select all computers or one group.");
            }
            var (start, install, arrive) = (form.Start ?? p.Start, form.Install ?? p.Install, form.Arrive ?? p.Arrive);
            if (!start && !install && !arrive)
            {
                return (null, "Select at least one time it is seen.");
            }
            (p.Name, p.Matches, p.Start, p.Install, p.Arrive, p.End, p.On, p.By, p.Changed) = (name, matches, start, install, arrive, form.End ?? p.End, form.On ?? p.On, by, Now);
            p.Block = form.Block ?? p.Block;
            // The form always says the computers: no group is every computer.
            p.Group = form.Matches is null ? p.Group : string.IsNullOrEmpty(form.Group) ? null : form.Group;
            if (adding)
            {
                f.Programs.Add(p);
            }
            file.Save(f);
            return (p, null);
        }
    }

    public WatchedProgram? SetOn(string id, bool on, string by)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (f.Programs.FirstOrDefault(x => x.Id == id) is not { } p)
            {
                return null;
            }
            (p.On, p.By, p.Changed) = (on, by, Now);
            file.Save(f);
            return p;
        }
    }

    /// <summary>Takes a program off the list. What was seen of it stays.</summary>
    public WatchedProgram? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = Read();
            if (f.Programs.FirstOrDefault(x => x.Id == id) is not { } p)
            {
                return null;
            }
            f.Programs.Remove(p);
            file.Save(f);
            return p;
        }
    }

    /// <summary>Tiers became groups: a program watched in one tier is watched in the group that tier became. Tier 0 is Servers, tier 2 is Workstations and tier 1 a group of its own.</summary>
    public void TiersToGroups()
    {
        lock (file.Gate)
        {
            var f = Read();
            var old = f.Programs.Where(p => p.Tier is not null).ToList();
            foreach (var p in old)
            {
                (p.Group, p.Tier) = (p.Tier switch { 0 => DeviceGroups.Servers, 1 => DeviceGroups.WasTierOne, _ => DeviceGroups.Workstations }, null);
            }
            if (old.Count > 0)
            {
                file.Save(f);
            }
        }
    }

    /// <summary>The computers a program is watched on, in words.</summary>
    public string Where(WatchedProgram p) => p.Group is null ? "all computers" : groups.Find(p.Group) is { } g ? $"computers in {g.Name}" : "computers in a group that was deleted";

    /// <summary>What a computer's client looks for: enabled programs that reach its group, plus a stamp that changes when any of that does, so the client only reconfigures then.
    /// mode is what its device policy says of watched programs: end them as each is set to, only report them (nothing is ended and no network is blocked), or do not look.</summary>
    public object ForClient(Client c, string mode)
    {
        var acts = mode == DevicePolicies.WatchEnd;
        var mine = All().Where(p => mode != DevicePolicies.WatchOff && p.On && (p.Group is null || groups.Holds(p.Group, c)))
            .Select(p => new
            {
                id = p.Id, name = p.Name, start = p.Start, install = p.Install, arrive = p.Arrive, end = acts && p.End,
                // Never block this server's own computer: nothing could reach Rabbid Lab to unblock it. (A DC's client skips itself.)
                block = acts && p.Block && !NetBlocks.ThisServer(c) && NetBlocks.Can(c),
                matches = p.Matches.Select(m => new { by = m.By, value = m.Value }).ToList(),
            }).ToList();
        var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(mine))))[..16];
        return new { stamp, programs = mine };
    }

    private static string? Cut(string? text, int most) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is { } t && t.Length > most ? t[..most] : text.Trim();

    /// <summary>A client saw one. Returns the sighting and whether it is new: the same sighting within 2 minutes is counted, not new. Null if the program is off the list or the form isn't a sighting.</summary>
    public (Sighting Seen, WatchedProgram Program, bool Fresh)? Saw(Client c, SeenForm form)
    {
        var how = form.How is Started or Running or Installed or Arrived ? form.How : null;
        lock (file.Gate)
        {
            var f = Read();
            if (how is null || f.Programs.FirstOrDefault(p => p.Id == form.Program) is not { } program)
            {
                return null;
            }
            var path = Cut(form.Path, 400);
            if (f.Seen.LastOrDefault(s => s.Client == c.Id && s.Program == program.Id && s.How == how && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)) is { } again && Now - again.Last < Same)
            {
                (again.Last, again.Times) = (Now, again.Times + 1);
                again.Ended |= form.Ended;
                again.Blocked |= form.Blocked;
                file.Save(f);
                return (again, program, false);
            }
            // A computer that reports more than this in an hour (its client taken over, say) is counted on its last one, not alerted on again, and can't push the other computers' sightings out of the list.
            if (f.Seen.Where(s => s.Client == c.Id && Now - s.Last < TimeSpan.FromHours(1)).ToList() is { Count: >= MostAnHour } lately)
            {
                var last = lately[^1];
                (last.Last, last.Times) = (Now, last.Times + 1);
                file.Save(f);
                return (last, program, false);
            }
            // When the client saw it; a clock that is ahead, or one sent long after, is this server's now.
            var at = DateTime.TryParse(form.At, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var said)
                && said.ToUniversalTime() is var utc && utc <= Now && Now - utc < TimeSpan.FromDays(7) ? utc : Now;
            var seen = new Sighting
            {
                Id = NewId(), At = at, Last = Now, Program = program.Id, ProgramName = program.Name, Client = c.Id, Computer = c.Computer, User = Cut(form.User, 128) ?? c.User, How = how,
                Path = path, Command = Cut(form.Command, 600), Hash = Cut(form.Hash, 64), Source = Cut(form.Source, 300),
                By = WatchBy.Words.ContainsKey(form.By ?? "") ? form.By! : "", Value = Cut(form.Value, MaxValue) ?? "", Ended = form.Ended, EndProblem = form.Ended ? null : Cut(form.EndProblem, 200),
                Blocked = form.Blocked,
            };
            f.Seen.Add(seen);
            f.Seen.RemoveAll(s => s.Last < Now.AddDays(-Days));
            if (f.Seen.Count > Kept)
            {
                f.Seen.RemoveRange(0, f.Seen.Count - Kept);
            }
            file.Save(f);
            return (seen, program, true);
        }
    }

    /// <summary>What happened, in a sentence: Mimikatz was started on PC-SHOP.</summary>
    public static string Title(Sighting s) => s.How switch
    {
        Installed => $"{s.ProgramName} was installed on {s.Computer}",
        Arrived => $"A file of {s.ProgramName} arrived on {s.Computer}",
        Running => $"{s.ProgramName} is running on {s.Computer}",
        _ => $"{s.ProgramName} was started on {s.Computer}",
    };

    /// <summary>The rest of it: where, who, how it was recognised and what the client did.</summary>
    public static string Text(Sighting s, WatchedProgram p)
    {
        var parts = new List<string>();
        if (s.Path is { } path)
        {
            parts.Add(s.How == Installed ? $"Listed under Installed apps as {path}." : $"{path}.");
        }
        if (s.Source is { } source)
        {
            parts.Add($"Came from {source}.");
        }
        if (s.User is { } user)
        {
            parts.Add(s.How == Arrived ? $"The file belongs to {user}." : s.How == Installed ? $"{user} was signed in." : $"Run by {user}.");
        }
        if (WatchBy.Words.TryGetValue(s.By, out var by))
        {
            parts.Add($"Matched by {char.ToLowerInvariant(by[0])}{by[1..]}: {s.Value}.");
        }
        if (s.How is Started or Running)
        {
            parts.Add(s.Ended ? "The client ended it." : p.End ? $"The client could not end it{(s.EndProblem is { } why ? $": {why}" : ".")}" : s.Blocked ? "The client did not end it." : "Nothing was done on the computer.");
        }
        if (s.Blocked)
        {
            parts.Add("The client blocked the computer's network.");
        }
        return string.Join(" ", parts);
    }

    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
}

public static class WatchingApi
{
    private static object View(HttpContext context, Watching watching, EventAlerts alerts, Alerts notes)
    {
        var seen = watching.Seen(Watching.Kept);
        var hidden = DeviceGroups.HiddenIds(context); // sightings on computers their roles have no level for are not theirs to see
        return new
        {
            programs = watching.All().Select(p =>
            {
                var mine = seen.Where(s => s.Program == p.Id).ToList();
                var to = alerts.ProgramChannels(p.Name);
                return new
                {
                    p.Id, p.Name, matches = p.Matches.Select(m => new { m.By, m.Value }), p.Group, p.Start, p.Install, p.Arrive, p.End, p.Block, p.On, builtIn = p.From == "builtin", p.By, p.Changed,
                    seen = mine.Sum(s => s.Times), last = mine.FirstOrDefault()?.Last, lastOn = mine.FirstOrDefault()?.Computer,
                    sendTo = notes.ChannelNames(to), loud = to.Contains(Channels.Console), alert = alerts.ProgramRules(p.Name).FirstOrDefault()?.Id,
                };
            }),
            // Where a program with no alert of its own is sent, and that alert, for a new program's window.
            sendTo = notes.ChannelNames(alerts.ProgramChannels("")), alert = alerts.ProgramRules("").FirstOrDefault()?.Id,
            seen = seen.Where(s => !hidden.Contains(s.Client)).Take(500).Select(s => new { s.Id, s.At, s.Last, s.Times, s.Program, s.ProgramName, s.Client, s.Computer, s.User, s.How, s.Path, s.Command, s.Hash, s.Source, s.By, s.Value, s.Ended, s.EndProblem, s.Blocked }),
            by = WatchBy.Words,
            canAlerts = Access.Can(context, Permissions.SensorsAlerts),
            needs = Watching.Since,
        };
    }

    public static void MapWatchingApi(this WebApplication app)
    {
        _ = app.Services.GetRequiredService<Watching>(); // made now, so the alerts know the programs' names

        app.MapGet("/api/devices/watch", (HttpContext context, Watching watching, EventAlerts alerts, Alerts notes) =>
            !Access.Can(context, Permissions.SeatsView) ? Access.NotAllowed() : Results.Ok(View(context, watching, alerts, notes)));

        app.MapPost("/api/devices/watch", (WatchForm form, HttpContext context, Watching watching, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsWatch) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (made, problem) = watching.Save(form, ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "watch.save", $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the watched program {made.Name}", "ok",
                $"On {watching.Where(made)}. {(made.End ? "Ended when it starts. " : "")}{(made.Block ? "The computer's network is blocked when it is seen. " : "")}Matched by {string.Join("; ", made.Matches.Select(m => $"{WatchBy.Words[m.By].ToLowerInvariant()} {m.Value}"))}");
            return Results.Ok(new { id = made.Id });
        });

        app.MapPost("/api/devices/watch/{id}/on", (string id, WatchOnForm form, HttpContext context, Watching watching, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsWatch) is { } refused)
            {
                return refused;
            }
            if (watching.SetOn(id, form.On, ActivityLog.Who(context)) is not { } p)
            {
                return Results.NotFound(new { error = "That program is no longer on the list." });
            }
            log.Record(context, "clients", "watch.on", $"{(form.On ? "Started" : "Stopped")} watching for {p.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/devices/watch/{id}/delete", (string id, HttpContext context, Watching watching, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsWatch) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (watching.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That program is no longer on the list." });
            }
            log.Record(context, "clients", "watch.delete", $"Deleted the watched program {gone.Name}");
            return Results.Ok();
        });

        // A client saw a watched program: written to the computer's activity and the activity log, then its alerts fire. A repeat within 2 minutes is counted, not alerted again.
        app.MapPost("/api/clients/seen", async (SeenForm form, HttpContext context, Clients clients, Watching watching, EventAlerts alerts, DeviceActivity activity, ActivityLog log, CancellationToken stop) =>
        {
            if (ClientsApi.Caller(context, clients) is not { Approved: not null } c)
            {
                return ClientsApi.Unknown();
            }
            if (watching.Saw(c, form) is not var (seen, program, fresh))
            {
                return Results.Ok(new { known = false });
            }
            // The client blocked the network over it: record that on the computer now, not at its next check-in.
            if (form.Blocked && clients.Find(c.Id) is { Blocked: null })
            {
                clients.Block(c.Id, "The client", $"{program.Name} was seen on this computer.", seen: true);
            }
            if (!fresh)
            {
                return Results.Ok(new { known = true });
            }
            var (title, text) = (Watching.Title(seen), Watching.Text(seen, program));
            activity.Note(c.Id, DeviceActivity.Watch, title, text, seen.User, bad: true);
            log.Record($"The client on {c.Computer}", ActivityLog.Address(context), "clients", "watch.seen", title, "warning", text);
            var account = seen.User is { } user && seen.How != Watching.Arrived ? user[(user.LastIndexOf('\\') + 1)..] : null;
            await alerts.Handle(new AlertFact(Watching.Event, title, text, Subject: account, Computer: c.Computer, Os: c.Os, What: seen.How, At: seen.Last, Program: program.Name), stop);
            return Results.Ok(new { known = true });
        });
    }
}
