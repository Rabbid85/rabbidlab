using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>programs the clients look for, and every time one was seen. In watch.json</summary>
public sealed partial class Watching
{
    public const string Event = "dev.program";

    /// <summary>older clients don't look for programs</summary>
    public const string Since = "1.1.505";

    public const string Started = "started";
    public const string Running = "running";
    public const string Installed = "installed";
    public const string Arrived = "arrived";

    public const int MaxPrograms = 200;
    public const int MaxMatches = 12;
    public const int MaxName = 60;
    public const int MaxValue = 200;
    public const int MaxAllowed = 100;

    // a script that starts it over and over
    private const int MostProcesses = 50;

    /// <summary>sightings we keep, oldest go first</summary>
    public const int Kept = 2000;
    public const int Days = 180;

    /// <summary>new sightings from one computer</summary>
    public const int MostAnHour = 20;

    // what the client did, as Text words it
    private static readonly string[] Outcomes =
    [
        "ended it",
        "could not end it",
        "did not end it",
        "blocked the file",
        "blocked the computer's network",
    ];

    /// <summary>seen again this soon, it's still the same one</summary>
    public static readonly TimeSpan Same = TimeSpan.FromMinutes(2);

    // an empty allow list must not change the stamp, every client would look at everything again
    private static readonly JsonSerializerOptions WithoutNulls = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly JsonFile<WatchFile> file;
    private readonly TimeProvider clock;
    private readonly DeviceGroups groups;

    public Watching(DataFolder folder, TimeProvider clock, EventAlerts alerts, DeviceGroups groups)
    {
        file = folder.Json<WatchFile>("watch.json", JsonStyle.Indented);
        this.clock = clock;
        this.groups = groups;
        alerts.Programs = () => [.. All().Select(p => p.Name)];
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public List<WatchedProgram> All()
    {
        lock (file.Gate)
        {
            return [.. Read().Programs];
        }
    }

    /// <summary>newest first</summary>
    public List<Sighting> Seen()
    {
        lock (file.Gate)
        {
            return [.. Read().Seen.OrderByDescending(s => s.Last)];
        }
    }

    /// <summary>no id adds one</summary>
    public (WatchedProgram? Program, string? Problem) Save(WatchForm form, string by)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var isNew = string.IsNullOrEmpty(form.Id);
            var program = isNew ? new WatchedProgram { Id = Ids.New() } : saved.Programs.Find(p => p.Id == form.Id);
            if (program is null)
            {
                return (null, "That program is no longer on the list.");
            }

            if (isNew && saved.Programs.Count >= MaxPrograms)
            {
                return (null, $"{Product.Title} watches up to {MaxPrograms} programs.");
            }

            var next = Merge(program, form);
            var problem = WhyNotName(saved, next) ?? WhyNotMatches(next) ?? WhyNotWhere(form, next);
            if (problem is not null)
            {
                return (null, problem);
            }

            next.By = by;
            next.Changed = Now;
            if (isNew)
            {
                saved.Programs.Add(next);
            }
            else
            {
                saved.Programs[saved.Programs.IndexOf(program)] = next;
            }
            file.Save(saved);
            return (next, null);
        }
    }

    public WatchedProgram? SetOn(string id, bool isOn, string by)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Programs.Find(p => p.Id == id) is not { } program)
            {
                return null;
            }

            program.On = isOn;
            program.By = by;
            program.Changed = Now;
            file.Save(saved);
            return program;
        }
    }

    /// <summary>what was seen of it stays</summary>
    public WatchedProgram? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Programs.Find(p => p.Id == id) is not { } program)
            {
                return null;
            }

            saved.Programs.Remove(program);
            file.Save(saved);
            return program;
        }
    }

    /// <summary>runs at start, for lists from before there were groups</summary>
    public void TiersToGroups()
    {
        lock (file.Gate)
        {
            var saved = Read();
            var withTier = saved.Programs.Where(p => p.Tier is not null).ToList();
            if (withTier.Count == 0)
            {
                return;
            }

            foreach (var program in withTier)
            {
                program.Group = program.Tier switch
                {
                    0 => DeviceGroups.Servers,
                    1 => DeviceGroups.WasTierOne,
                    _ => DeviceGroups.Workstations,
                };
                program.Tier = null;
            }
            file.Save(saved);
        }
    }

    /// <summary>the computers it's watched on, for the activity log</summary>
    public string Where(WatchedProgram program)
    {
        if (program.Group is null)
        {
            return "all computers";
        }
        return groups.Find(program.Group) is { } group ? $"computers in {group.Name}" : "computers in a group that was deleted";
    }

    /// <summary>what one client looks for. It only sets itself up again when the stamp changes</summary>
    public object ForClient(Client client, string mode)
    {
        var isActing = mode == DevicePolicies.WatchEnd;

        // blocked, this server couldn't be reached to unblock it
        var canBlock = isActing && !NetBlocks.ThisServer(client) && NetBlocks.Can(client);
        var watched = mode == DevicePolicies.WatchOff ? [] : All().Where(program => IsFor(program, client));
        var programs = watched
            .Select(program => new
            {
                id = program.Id,
                name = program.Name,
                start = program.Start,
                install = program.Install,
                arrive = program.Arrive,
                end = isActing && program.End,
                block = canBlock && program.Block,
                matches = program.Matches.Select(match => new { by = match.By, value = match.Value }).ToList(),
                allow = AllowedOn(program, client),
            })
            .ToList();
        var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(programs, WithoutNulls))))[..16];
        return new { stamp, programs };
    }

    /// <summary>a client saw one. IsNew is false when it only counts up, null when it makes no sense</summary>
    public (Sighting Seen, WatchedProgram Program, bool IsNew)? Saw(Client client, SeenForm form)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var isKnownWay = form.How is Started or Running or Installed or Arrived;
            if (!isKnownWay || saved.Programs.Find(p => p.Id == form.Program) is not { } program)
            {
                return null;
            }

            if (SeenJustNow(saved, client, form) is { } same)
            {
                CountUp(same);
                AddProcess(same, form);
                same.Ended |= form.Ended;
                same.Blocked |= form.Blocked;
                same.FileBlocked |= form.FileBlocked;
                file.Save(saved);
                return (same, program, false);
            }

            // a hacked client could push everyone else's off the list, so it only counts up
            var lastHour = saved.Seen.Where(s => s.Client == client.Id && Now - s.Last < TimeSpan.FromHours(1)).ToList();
            if (lastHour.Count >= MostAnHour)
            {
                CountUp(lastHour[^1]);
                file.Save(saved);
                return (lastHour[^1], program, false);
            }

            var sighting = NewSighting(client, program, form);
            saved.Seen.Add(sighting);
            saved.Seen.RemoveAll(s => s.Last < Now.AddDays(-Days));
            saved.Seen.RemoveRange(0, Math.Max(0, saved.Seen.Count - Kept));
            file.Save(saved);
            return (sighting, program, true);
        }
    }

    /// <summary>allowed there. One a client stopped anyway still gets its alert</summary>
    public bool IsAllowed(Client client, SeenForm form)
    {
        if (form.Ended || form.FileBlocked)
        {
            return false;
        }

        var program = All().Find(p => p.Id == form.Program);
        return program is not null
            && AllowedFor(program, client).Any(one => one.Covers(Cut(form.Path, 400), Cut(form.Hash, 64), Cut(form.Command, 600)));
    }

    public Sighting? FindSeen(string id)
    {
        lock (file.Gate)
        {
            return Read().Seen.Find(s => s.Id == id);
        }
    }

    /// <summary>it isn't running anymore, because somebody ended it or by itself</summary>
    public void Stopped(string id, bool isEnded)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Seen.Find(s => s.Id == id) is not { } seen)
            {
                return;
            }

            seen.Ended |= isEnded;
            seen.Gone = !seen.Ended;
            file.Save(saved);
        }
    }

    /// <summary>what was seen is fine, on that computer or on all of them</summary>
    public string? Allow(Sighting seen, bool isEverywhere, string by)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Programs.Find(p => p.Id == seen.Program) is not { } program)
            {
                return "That program is no longer on the list.";
            }
            if (seen.Path is null)
            {
                return "It is not known which file it was, so it cannot be allowed.";
            }

            var allowed = new AllowedProgram
            {
                Id = Ids.New(),
                Client = isEverywhere ? null : seen.Client,
                Computer = isEverywhere ? null : seen.Computer,
                Path = seen.Path,
                Hash = seen.Hash,
                Command = seen.By == WatchBy.Command ? seen.Command : null,
                By = by,
                At = Now,
            };
            program.Allowed.RemoveAll(one =>
                (isEverywhere || one.Client == seen.Client)
                && one.Command == allowed.Command
                && one.Covers(seen.Path, seen.Hash, seen.Command));
            if (program.Allowed.Count >= MaxAllowed)
            {
                return $"Up to {MaxAllowed} files and commands of one program can be allowed. Remove one first.";
            }
            program.Allowed.Add(allowed);
            file.Save(saved);
            return null;
        }
    }

    /// <summary>back to setting off the alert</summary>
    public (WatchedProgram Program, AllowedProgram Allowed)? Disallow(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            foreach (var program in saved.Programs)
            {
                if (program.Allowed.Find(one => one.Id == id) is { } allowed)
                {
                    program.Allowed.Remove(allowed);
                    file.Save(saved);
                    return (program, allowed);
                }
            }
            return null;
        }
    }

    public static string Title(Sighting seen)
    {
        // the program itself may not even be there, only its text in another program's command
        var isCommand = seen.By == WatchBy.Command;
        var what = isCommand ? $"A command that matched {seen.ProgramName}" : seen.ProgramName;

        return seen.How switch
        {
            Installed => $"{seen.ProgramName} was installed on {seen.Computer}",
            Arrived => $"A file of {seen.ProgramName} arrived on {seen.Computer}",
            Running => $"{what} is running on {seen.Computer}",
            _ when isCommand => $"{what} was run on {seen.Computer}",
            _ => $"{what} was started on {seen.Computer}",
        };
    }

    /// <summary>where, who, how we knew and what the client did about it</summary>
    public static string Text(Sighting seen, WatchedProgram program)
    {
        var parts = new List<string>();
        if (seen.Path is not null)
        {
            parts.Add(seen.How == Installed ? $"Listed under Installed apps as {seen.Path}." : $"{seen.Path}.");
        }

        if (seen.Source is not null)
        {
            parts.Add($"Came from {seen.Source}.");
        }

        if (seen.User is not null)
        {
            parts.Add(WhoseText(seen));
        }

        if (WatchBy.Words.TryGetValue(seen.By, out var by))
        {
            parts.Add($"Matched by {PlainText.LowerFirst(by)}: {seen.Value}.");
        }

        if (seen.How is Started or Running)
        {
            parts.Add(EndedText(seen, program));
        }

        if (seen.FileBlocked)
        {
            parts.Add("The client blocked the file, so it cannot be started.");
        }

        if (seen.Blocked)
        {
            parts.Add("The client blocked the computer's network.");
        }
        return string.Join(" ", parts);
    }

    /// <summary>Text with ** around what the client did</summary>
    public static string Marked(string text) => Outcomes.Aggregate(text, AlertCard.Bold);

    private static string WhoseText(Sighting seen) => seen.How switch
    {
        Arrived => $"The file belongs to {seen.User}.",
        Installed => $"{seen.User} was signed in.",
        _ => $"Run by {seen.User}.",
    };

    private static string EndedText(Sighting seen, WatchedProgram program)
    {
        if (seen.Ended)
        {
            return "The client ended it.";
        }

        if (program.End)
        {
            return seen.EndProblem is null ? "The client could not end it." : $"The client could not end it: {seen.EndProblem}";
        }
        return seen.Blocked || seen.FileBlocked ? "The client did not end it." : "Nothing was done on the computer.";
    }

    private WatchFile Read()
    {
        var saved = file.Read();
        if (!saved.Seeded)
        {
            saved.Programs.InsertRange(0, WatchPresets.All(Now));
            saved.Seeded = true;
            file.Save(saved);
        }
        return saved;
    }

    private static IEnumerable<AllowedProgram> AllowedFor(WatchedProgram program, Client client) =>
        program.Allowed.Where(one => one.Client is null || one.Client == client.Id);

    // null when there's nothing, see WithoutNulls
    private static object? AllowedOn(WatchedProgram program, Client client)
    {
        var allowed = AllowedFor(program, client).Select(one => new { path = one.Path, hash = one.Hash, command = one.Command }).ToList();
        return allowed.Count == 0 ? null : allowed;
    }

    private bool IsFor(WatchedProgram program, Client client) =>
        program.On && (program.Group is null || groups.Holds(program.Group, client));

    // a copy, so a refused change leaves the saved one alone
    private static WatchedProgram Merge(WatchedProgram program, WatchForm form)
    {
        var next = new WatchedProgram
        {
            Id = program.Id,
            From = program.From,
            Name = (form.Name ?? program.Name).Trim(),
            Matches = program.Matches,
            Group = program.Group,
            Start = form.Start ?? program.Start,
            Install = form.Install ?? program.Install,
            Arrive = form.Arrive ?? program.Arrive,
            End = form.End ?? program.End,
            Block = form.Block ?? program.Block,
            On = form.On ?? program.On,
            Allowed = program.Allowed,
        };

        // the window always sends both, and no group there is every computer
        if (form.Matches is not null)
        {
            next.Matches =
            [
                .. form.Matches
                    .OfType<WatchMatch>()
                    .Select(match => new WatchMatch { By = match.By ?? "", Value = match.Value?.Trim() ?? "" }),
            ];
            next.Group = string.IsNullOrEmpty(form.Group) ? null : form.Group;
        }
        return next;
    }

    private static string? WhyNotName(WatchFile saved, WatchedProgram next)
    {
        if (next.Name.Length == 0)
        {
            return "Enter a name.";
        }

        if (next.Name.Length > MaxName)
        {
            return $"A name can be up to {MaxName} characters.";
        }

        var isTaken = saved.Programs.Any(p => p.Id != next.Id && p.Name.Equals(next.Name, StringComparison.OrdinalIgnoreCase));
        return isTaken ? $"{next.Name} is already on the list." : null;
    }

    private static string? WhyNotMatches(WatchedProgram next)
    {
        if (next.Matches.Count == 0)
        {
            return "Add at least one way to match it.";
        }

        if (next.Matches.Count > MaxMatches)
        {
            return $"A program can be matched up to {MaxMatches} ways.";
        }
        return next.Matches.Select(WhyNotMatch).FirstOrDefault(problem => problem is not null);
    }

    private string? WhyNotWhere(WatchForm form, WatchedProgram next)
    {
        if (form.Matches is not null && next.Group is not null && groups.Find(next.Group) is null)
        {
            return "Select all computers or one group.";
        }
        return next.Start || next.Install || next.Arrive ? null : "Select at least one time it is seen.";
    }

    // * or two letters would match half of what's running
    private static string? WhyNotMatch(WatchMatch match)
    {
        if (!WatchBy.Words.ContainsKey(match.By))
        {
            return "Select how to match.";
        }

        var value = match.Value;
        if (value.Length == 0)
        {
            return "Enter a value for each match, or remove it.";
        }

        if (value.Length > MaxValue)
        {
            return $"A value can be up to {MaxValue} characters.";
        }

        var letters = CountLetters(match);
        return match.By switch
        {
            WatchBy.Hash when !Sha256().IsMatch(value) => "A SHA-256 hash is 64 characters, 0 to 9 and A to F.",
            WatchBy.Hash => null,
            WatchBy.Name when value.IndexOfAny(['\\', '/', ':', '"', '<', '>', '|']) >= 0 =>
                "Enter a file name without its folder, such as mimikatz*.exe.",
            WatchBy.Text when letters < 6 => "Enter at least 6 characters of text to look for inside a file.",
            WatchBy.Text => null,
            WatchBy.Command when letters < 4 => "Enter at least 4 characters of the command line.",
            _ when letters < 3 => "Enter at least 3 characters besides * and ?.",
            _ => null,
        };
    }

    // .exe doesn't count, *.exe is everything
    private static int CountLetters(WatchMatch match)
    {
        var dot = match.Value.LastIndexOf('.');
        var text = match.By == WatchBy.Name && dot > 0 ? match.Value[..dot] : match.Value;
        return text.Count(c => c is not ('*' or '?' or '.' or ' '));
    }

    private Sighting? SeenJustNow(WatchFile saved, Client client, SeenForm form)
    {
        var path = Cut(form.Path, 400);
        var last = saved.Seen.FindLast(s =>
            s.Client == client.Id
            && s.Program == form.Program
            && s.How == form.How
            && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        return last is not null && Now - last.Last < Same ? last : null;
    }

    private void CountUp(Sighting seen)
    {
        seen.Last = Now;
        seen.Times++;
    }

    private static void AddProcess(Sighting seen, SeenForm form)
    {
        if (form.Pid > 4 && Cut(form.Started, 40) is { } started && seen.Processes.Count < MostProcesses)
        {
            seen.Processes.Add(new SeenProcess(form.Pid, started));
        }
    }

    private Sighting NewSighting(Client client, WatchedProgram program, SeenForm form)
    {
        var seen = ToSighting(client, program, form);
        AddProcess(seen, form);
        return seen;
    }

    private Sighting ToSighting(Client client, WatchedProgram program, SeenForm form) => new()
    {
        Id = Ids.New(),
        At = SentTime.Recent(form.At, Now),
        Last = Now,
        Program = program.Id,
        ProgramName = program.Name,
        Client = client.Id,
        Computer = client.Computer,
        User = Cut(form.User, 128) ?? client.User,
        How = form.How!,
        Path = Cut(form.Path, 400),
        Command = Cut(form.Command, 600),
        Hash = Cut(form.Hash, 64),
        Source = Cut(form.Source, 300),
        By = WatchBy.Words.ContainsKey(form.By ?? "") ? form.By! : "",
        Value = Cut(form.Value, MaxValue) ?? "",
        Ended = form.Ended,
        EndProblem = form.Ended ? null : Cut(form.EndProblem, 200),
        Blocked = form.Blocked,
        FileBlocked = form.FileBlocked,
    };

    private static string? Cut(string? text, int longest)
    {
        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            return null;
        }
        return trimmed.Length > longest ? trimmed[..longest] : trimmed;
    }

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256();
}
