using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>An exported file someone is importing: what it holds, and how far each thing in it is.</summary>
public sealed class TemplateImport
{
    public const string Importing = "busy";
    public const string Imported = "done";
    public const string Failed = "failed";

    public required string Id { get; init; }
    public required string File { get; init; }
    public required string By { get; init; }
    public required DateTimeOffset At { get; init; }
    public required TemplateContents Contents { get; init; }

    public Lock Gate { get; } = new();
    public bool Running { get; set; }

    /// <summary>What was imported or is being, by its key in the file: how it went, and what is left to do or why not.</summary>
    public Dictionary<string, (string State, string? Note)> States { get; } = [];

    /// <summary>What could not be set in Settings, Active Directory.</summary>
    public List<string> Problems { get; } = [];
}

/// <summary>What the page sends to import: the keys ticked, and the answers by question.</summary>
public sealed record TemplateImportForm(List<string>? Picks, Dictionary<string, List<string>>? Answers);

/// <summary>Importing a file another company's Rabbid Lab exported (Settings, Company templates, Import). Each thing goes through the same checks as one made by hand, keeps its id so a later file is recognised, and leaves what this
/// company filled in as it is. Jobs and workflows arrive disabled.</summary>
public sealed class TemplateImports(DataFolder folder, TemplateFiles files, Jobs jobs, Workflows workflows, PersonJobs people, DeviceScripts scripts, DeviceApps apps, SoftwareGroups swgroups, SetupStore setups, Imaging imaging,
    Images images, DevicePolicies policies, DeviceGroups groups, Clients clients, Roles roles, Alerts alerts, Channels channels, IDirectoryTools directory, InstallerShare share, ActivityLog log, TimeProvider clock, ILogger<TemplateImports> logger)
{
    public const long MostUpload = 32L * 1024 * 1024 * 1024;
    private const long MostSetup = 64L * 1024 * 1024;
    private const int MostThings = 3000;
    private static readonly TimeSpan Kept = TimeSpan.FromHours(12);
    private const string NotOne = "This is not a file that Company templates exported.";

    private readonly string dir = Path.Combine(folder.Path, "Imports");
    private readonly Dictionary<string, TemplateImport> all = [];
    private readonly Lock gate = new();
    private readonly SemaphoreSlim one = new(1, 1);
    private bool cleaned;

    // --- The file ---

    /// <summary>Keeps an uploaded file until it is imported or closed, and reads what is in it. Why it can't be imported, or null with the import.</summary>
    public async Task<(TemplateImport? Import, string? Problem)> Add(Stream body, long length, string by, CancellationToken stop)
    {
        Clean(by);
        Directory.CreateDirectory(dir);
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace < length + 1024L * 1024 * 1024)
        {
            return (null, "There is not enough free disk space on this server for the file.");
        }
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var path = Path.Combine(dir, id + TemplateFiles.Extension);
        try
        {
            await using (var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
            {
                await body.CopyToAsync(to, stop);
            }
            var (contents, problem) = await Read(path, stop);
            if (contents is null)
            {
                Drop(path);
                return (null, problem);
            }
            var import = new TemplateImport { Id = id, File = path, By = by, At = clock.GetUtcNow(), Contents = contents };
            lock (gate)
            {
                all[id] = import;
            }
            return (import, null);
        }
        catch
        {
            Drop(path);
            throw;
        }
    }

    public TemplateImport? Find(string id, string by)
    {
        lock (gate)
        {
            return all.TryGetValue(id, out var i) && i.By == by ? i : null;
        }
    }

    public void Close(TemplateImport import)
    {
        lock (import.Gate)
        {
            if (import.Running)
            {
                return; // the next upload takes it away
            }
        }
        lock (gate)
        {
            all.Remove(import.Id);
        }
        Drop(import.File);
    }

    // One import at a time for each person; and what an earlier run of the server left behind goes.
    private void Clean(string by)
    {
        List<TemplateImport> old;
        lock (gate)
        {
            if (!cleaned && Directory.Exists(dir))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*" + TemplateFiles.Extension))
                {
                    Drop(file);
                }
            }
            cleaned = true;
            old = [.. all.Values.Where(i => i.By == by || i.At + Kept < clock.GetUtcNow())];
        }
        old.ForEach(Close);
    }

    private void Drop(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "The imported file {Path} could not be deleted", path);
        }
    }

    private static async Task<(TemplateContents? Contents, string? Problem)> Read(string path, CancellationToken stop)
    {
        try
        {
            await using var zip = await ZipFile.OpenReadAsync(path, stop);
            if (zip.Entries.Count > MostThings || zip.GetEntry("setup.json") is not { } entry || entry.Length > MostSetup)
            {
                return (null, NotOne);
            }
            using var text = new MemoryStream();
            await using (var from = await entry.OpenAsync(stop))
            {
                await Copy(from, text, MostSetup, stop);
            }
            using var json = JsonDocument.Parse(text.ToArray());
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.Number || HasNull(json.RootElement))
            {
                return (null, NotOne);
            }
            if (format.TryGetInt32(out var number) && number > new TemplateContents().Format)
            {
                return (null, $"This file was exported by a newer version of {Product.Title}. Update this server, then import it.");
            }
            var c = json.RootElement.Deserialize<TemplateContents>(TemplateFiles.Json)!;
            return Problem(c, zip) is { } problem ? (null, problem) : (c, null);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException)
        {
            return (null, NotOne);
        }
    }

    // No value in an exported file is ever null, so one that is was not written by an export.
    private static bool HasNull(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null => true,
        JsonValueKind.Array => e.EnumerateArray().Any(HasNull),
        JsonValueKind.Object => e.EnumerateObject().Any(p => HasNull(p.Value)),
        _ => false,
    };

    // Why the contents can't be used, or null. Puts right what a file may leave open: a job for one computer of the other company has none here.
    private static string? Problem(TemplateContents c, ZipArchive zip)
    {
        var keys = TemplateView.Items(c).Select(i => i.Key).ToList();
        var ids = keys.Select(TemplateView.IdOf).Concat(c.Blocks.Select(b => b.Id)).ToList();
        if (keys.Count is 0 or > MostThings || keys.Any(k => !TemplateView.IdFits(TemplateView.KindOf(k), TemplateView.IdOf(k))) || c.Blocks.Any(b => !TemplateView.IdFits("block", b.Id)) || ids.Distinct().Count() != ids.Count)
        {
            return NotOne;
        }
        if (c.PersonJobs.SelectMany(j => j.Steps).Any(s => PersonSteps.All.All(k => k.Key != s.Kind)))
        {
            return $"This file has a step that this version of {Product.Title} does not have. Update this server, then import it.";
        }
        foreach (var i in c.Installers)
        {
            if (c.Packages.All(a => a.Id != i.Package) || i.For is not ("path" or "files" or "detect") || !Folders.IsName(i.Name) || (i.Entry is not null && (i.Entry != $"installers/{i.Package}/{i.For}/{i.Name}" || zip.GetEntry(i.Entry) is null)))
            {
                return NotOne;
            }
        }
        c.Asks = [.. c.Asks.Where(a => TemplateFiles.Asks.ContainsKey(a.Key)).Select(a => a with { For = [.. a.For.Where(p => TemplateFiles.Fits(c, a.Key, p))] }).Where(a => a.For.Count > 0)];
        foreach (var on in c.Jobs)
        {
            Loosen(on);
        }
        foreach (var on in c.Workflows)
        {
            Loosen(on);
        }
        return null;
    }

    // A condition that named one computer lost its text: without it the job would run on all of them.
    private static void Loosen(Job j)
    {
        if (RunsOn.Narrows(j.If) && string.IsNullOrWhiteSpace(j.IfText))
        {
            (j.If, j.IfText, j.Groups, j.Clients) = (RunsOn.Always, null, [], []);
        }
    }

    private static void Loosen(Workflow w)
    {
        if (RunsOn.Narrows(w.If) && string.IsNullOrWhiteSpace(w.IfText))
        {
            (w.If, w.IfText, w.Groups, w.Clients) = (RunsOn.Always, null, [], []);
        }
    }

    private static async Task Copy(Stream from, Stream to, long most, CancellationToken stop)
    {
        var buffer = new byte[128 * 1024];
        for (long sum = 0; await from.ReadAsync(buffer, stop) is > 0 and var got;)
        {
            if ((sum += got) > most)
            {
                throw new InvalidDataException("An entry is larger than it says.");
            }
            await to.WriteAsync(buffer.AsMemory(0, got), stop);
        }
    }

    // --- Next to what is here ---

    /// <summary>The file with the ids of what is here in place of its own, everything here it can be compared with, and which key in the file is which here.</summary>
    private sealed record Compared(TemplateContents File, TemplateContents Here, IReadOnlyDictionary<string, string> Keys)
    {
        public Dictionary<string, object> Next { get; } = TemplateView.Items(File).ToDictionary(i => i.Key, i => i.Item);
        public Dictionary<string, object> Now { get; } = TemplateView.Items(Here).ToDictionary(i => i.Key, i => i.Item);
    }

    private Compared Compare(TemplateContents c)
    {
        var things = files.Things();
        var here = things.Select(t => (Kind: TemplateView.KindOf(t.Key), t.Key, t.Name)).ToList();
        Dictionary<string, string> ids = [], keys = [];
        var its = TemplateView.Items(c).ToList();
        var taken = its.Select(i => i.Key).Where(k => here.Any(h => h.Key == k)).ToHashSet();
        foreach (var (key, name, _) in its)
        {
            var kind = TemplateView.KindOf(key);
            // The same thing by its id, or one of the same name that was made here.
            var found = taken.Contains(key) ? key : here.FirstOrDefault(h => h.Kind == kind && !taken.Contains(h.Key) && string.Equals(h.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).Key;
            if (found is not null)
            {
                taken.Add(found);
                ids[TemplateView.IdOf(key)] = TemplateView.IdOf(found);
            }
            keys[key] = found ?? key;
        }
        var with = files.Of(TemplateFiles.With(keys.Values, things), installers: false);
        with.Jobs.ForEach(Loosen);
        with.Workflows.ForEach(Loosen);
        return new Compared(TemplateView.With(c, ids), with, keys);
    }

    /// <summary>Everything in the file next to what is here, the questions left to answer, and how far the import is.</summary>
    public object View(TemplateImport import)
    {
        var c = Compare(import.Contents);
        Dictionary<string, (string State, string? Note)> states;
        bool running;
        lock (import.Gate)
        {
            (states, running) = (new(import.States), import.Running);
        }
        var back = c.Keys.ToDictionary(k => k.Value, k => k.Key);
        var rows = TemplateView.Items(import.Contents).Select(i =>
        {
            var key = c.Keys[i.Key];
            var difference = c.Now.TryGetValue(key, out var now) ? TemplateView.Difference(c.Here, now, c.File, c.Next[key]) : null;
            var (state, note) = states.TryGetValue(i.Key, out var went) ? went : (now is null ? "new" : difference is null ? "same" : "diff", difference);
            return new { key = i.Key, kind = TemplateView.KindOf(i.Key) switch { "pjob" => "job", "pflow" => "flow", var k => k }, name = i.Name, state, what = note, here = now is not null, needs = TemplateView.Needs(import.Contents, i.Item) };
        }).ToList();
        var ad = directory.State();
        return new
        {
            id = import.Id, name = import.Contents.Name, about = import.Contents.About, made = import.Contents.Made, running, rows, problems = import.Problems, ad = ad is { ReadOnly: false },
            asks = c.File.Asks.Where(a => a.Key != "computers").Select(a => (Ask: a, Left: a.For.Where(p => !Answered(c, a.Key, p, ad)).ToList())).Where(a => a.Left.Count > 0).Select(a => new
            {
                key = a.Ask.Key, label = TemplateFiles.Asks[a.Ask.Key], @for = a.Left.Select(p => back[p.Of]).Distinct(), must = a.Left.Where(p => Must(c.File, a.Ask.Key, p)).Select(p => back[p.Of]).Distinct(),
            }),
            images = images.All().Select(i => new { id = i.Id, name = i.Name }),
            channels = channels.Brief(),
        };
    }

    /// <summary>One thing as it is here and as it is in the file, line by line, with the text of a script.</summary>
    public object? Item(TemplateImport import, string key)
    {
        var c = Compare(import.Contents);
        if (!c.Keys.TryGetValue(key, out var its))
        {
            return null;
        }
        var (now, next) = (c.Now.GetValueOrDefault(its), c.Next[its]);
        return new { here = now is null ? null : TemplateView.Lines(c.Here, now), file = TemplateView.Lines(c.File, next), hereText = (now as DeviceScript)?.Text, fileText = (next as DeviceScript)?.Text };
    }

    // --- What each company fills in ---

    private static T? Nth<T>(IEnumerable<T> all, int n) where T : class => all.Skip(n).FirstOrDefault();

    // What this company has already filled in for a step: the same kind of step in its own version of the job, without the fields that stay in the file.
    private List<string> Filled(Compared c, TemplatePlace p)
    {
        if (p.Step is not { } at || p.Value is not { } value || people.Job(TemplateView.IdOf(p.Of)) is not { } was || c.Next[p.Of] is not PersonJob next)
        {
            return [];
        }
        var kind = next.Steps[at].Kind;
        var step = Nth(was.Steps.Where(s => s.Kind == kind), next.Steps.Take(at).Count(s => s.Kind == kind));
        return [.. PersonSteps.Lines(step?.Values.GetValueOrDefault(value)).Where(l => !TemplateFiles.OnlyField(l))];
    }

    private static List<ScanTarget> Ranges(Job? was, Job next, int at) => Nth((was?.Steps ?? []).Where(s => s.Kind == Jobs.Scan), next.Steps.Take(at).Count(s => s.Kind == Jobs.Scan))?.Scan?.Targets ?? [];

    private bool Answered(Compared c, string ask, TemplatePlace p, DirectoryToolsState? ad)
    {
        var id = TemplateView.IdOf(p.Of);
        return ask switch
        {
            "newou" when p.Value is null => ad is not null && !ad.NewUsers.StartsWith("CN=Users,", StringComparison.OrdinalIgnoreCase),
            "member" => ad?.NewUserGroups is { Count: > 0 },
            "leavers" => ad?.LeaverOu is { Length: > 0 },
            "archive" when p.Value is null => ad?.ArchiveShare is { Length: > 0 },
            "ranges" => c.Next[p.Of] is Job next && Ranges(jobs.Find(id), next, p.Step ?? 0).Count > 0,
            "share" => apps.Find(id)?.Path is { Length: > 0 },
            "image" => setups.Find(id)?.Image is { Length: > 0 },
            "scope" => roles.Find(id)?.Scope.Count > 0,
            "alerts" => alerts.Type(id)?.To.Count > 0,
            "choices" => people.Job(id)?.Fields.FirstOrDefault(f => f.Label == p.Name)?.Choices.Any(TemplateFiles.Domain) == true,
            _ => Filled(c, p).Count > 0,
        };
    }

    // Whether the thing can't be made without an answer.
    private static bool Must(TemplateContents c, string ask, TemplatePlace p) => ask is "ranges" or "share" or "scope" or "home" or "groups"
        || (ask == "choices" && c.PersonJobs.First(j => $"pjob:{j.Id}" == p.Of).Fields.First(f => f.Label == p.Name).Choices.Count == 0)
        || (ask == "people" && p is { Value: "to", Step: { } at } && c.PersonJobs.First(j => $"pjob:{j.Id}" == p.Of).Steps[at] is { Kind: "email" } email && string.IsNullOrEmpty(email.Values.GetValueOrDefault("to")));

    // --- The import ---

    private sealed record Work(TemplateImport Import, Compared C, IReadOnlyDictionary<string, List<string>> Answers, string By, Who Who)
    {
        public IReadOnlyList<string> Answer(string ask) => Answers.GetValueOrDefault(ask) ?? [];

        public IEnumerable<TemplatePlace> Asked(string ask, string key) => C.File.Asks.Where(a => a.Key == ask).SelectMany(a => a.For).Where(p => p.Of == key);
    }

    /// <summary>Starts the import of these things, with what they need that is not here yet. Why it can't start, or null.</summary>
    public string? Start(TemplateImport import, TemplateImportForm form, Who who, string? from)
    {
        var answers = (form.Answers ?? []).ToDictionary(a => a.Key, a => (a.Value ?? []).Select(x => x?.Trim() ?? "").Where(x => x.Length is > 0 and <= 400 && !x.Any(char.IsControl)).Distinct().Take(200).ToList());
        if (answers.GetValueOrDefault("share") is { Count: > 0 } to && share.FolderProblem(to[0]) is { } bad)
        {
            return bad;
        }
        var c = Compare(import.Contents);
        var things = TemplateView.Items(c.File).ToList();
        HashSet<string> go = [];
        Stack<string> left = new((form.Picks ?? []).Select(k => c.Keys.GetValueOrDefault(k)).OfType<string>());
        while (left.TryPop(out var key))
        {
            if (go.Add(key))
            {
                foreach (var need in TemplateView.Needs(c.File, c.Next[key]).Where(n => !c.Now.ContainsKey(n)))
                {
                    left.Push(need);
                }
            }
        }
        // What is the same here already stays untouched.
        go.RemoveWhere(k => c.Now.TryGetValue(k, out var now) && TemplateView.Difference(c.Here, now, c.File, c.Next[k]) is null);
        if (go.Count == 0)
        {
            return "Select at least one item to import.";
        }
        lock (import.Gate)
        {
            if (import.Running)
            {
                return "This file is already being imported.";
            }
            import.Running = true;
            import.Problems.Clear();
        }
        var work = new Work(import, c, answers, import.By, who);
        _ = Task.Run(() => Run(work, [.. things.Where(t => go.Contains(t.Key))], from));
        return null;
    }

    private async Task Run(Work w, IReadOnlyList<(string Key, string Name, object Item)> its, string? from)
    {
        var import = w.Import;
        var back = w.C.Keys.ToDictionary(k => k.Value, k => k.Key);
        void Say(string key, string state, string? note)
        {
            lock (import.Gate)
            {
                import.States[back[key]] = (state, note);
            }
        }
        List<string> done = [], failed = [];
        await one.WaitAsync();
        try
        {
            foreach (var (key, name, item) in its)
            {
                Say(key, TemplateImport.Importing, null);
                string? problem, note = null;
                try
                {
                    var missing = TemplateView.Needs(w.C.File, item).FirstOrDefault(n => !Here(n));
                    (problem, note) = missing is not null ? ($"It needs {TemplateView.Items(w.C.File).First(i => i.Key == missing).Name}, which was not imported.", null) : await Save(w, key, item);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    problem = e.Message;
                }
                catch (Exception e)
                {
                    logger.LogError(e, "Importing {Name} failed", name);
                    problem = "It could not be saved. The server log says why.";
                }
                Say(key, problem is null ? TemplateImport.Imported : TemplateImport.Failed, problem ?? note);
                (problem is null ? done : failed).Add(problem is null ? name : $"{name}: {problem}");
            }
            await Settings(w, its.Select(i => i.Key).ToHashSet());
        }
        catch (Exception e)
        {
            logger.LogError(e, "The import of {Template} stopped", import.Contents.Name);
        }
        finally
        {
            one.Release();
            lock (import.Gate)
            {
                import.Running = false;
            }
        }
        var detail = string.Join(". ", new[] { done.Count > 0 ? $"Imported {string.Join(", ", done)}" : null, failed.Count > 0 ? $"Not imported: {string.Join(" ", failed)}" : null }.OfType<string>());
        log.Record(w.By, from, "admin", "template.import", $"Imported from the company template {import.Contents.Name}", failed.Count > 0 ? done.Count > 0 ? "warning" : "failed" : "ok", detail);
    }

    // Whether something the file names is here now.
    private bool Here(string key)
    {
        var id = TemplateView.IdOf(key);
        return TemplateView.KindOf(key) switch
        {
            "script" => scripts.Find(id) is not null, "app" => apps.Find(id) is not null, "swgroup" => swgroups.Find(id) is not null, "policy" => policies.Find(id) is not null, "group" => groups.Find(id) is not null,
            "setup" => setups.Find(id) is not null, "job" => jobs.Find(id) is not null, "pjob" => people.Job(id) is not null, _ => false,
        };
    }

    // Saves one thing. Why it can't be, and what is left to do once it is.
    private async Task<(string? Problem, string? Note)> Save(Work w, string key, object item)
    {
        switch (item)
        {
            case AlertType t:
                var type = alerts.Type(t.Id);
                return (alerts.SaveType(type?.Id, new AlertTypeForm(t.Name, t.After, t.Again, t.Back, type?.To is { Count: > 0 } to ? to : [.. w.Answer("alerts")], false), t.Id).Problem, null);
            case DeviceScript s:
                return (Script(s, w.By), null);
            case DeviceApp a:
                return await Package(w, key, a);
            case SoftwareGroup g:
                return (swgroups.Save(new SoftwareGroupForm(swgroups.Find(g.Id)?.Id, g.Name, g.About, g.Apps), w.By, g.Id).Problem, null);
            case DevicePolicy p:
                return (Policy(w, p), null);
            case DeviceGroup g:
                var (made, why) = groups.Save(groups.Find(g.Id)?.Id, g.Name, g.Parent, w.By, g.Id);
                return (made is null ? why : w.C.File.GroupPolicies.GetValueOrDefault(g.Id) is { } its ? policies.Use(made.Id, its) : null, null);
            case Setup s:
                return Setup(w, s);
            case Job j:
                return OnComputers(w, key, j);
            case Workflow f:
                return OnComputers(w, key, f);
            case PersonJob j:
                return (Person(w, key, j), null);
            case PersonFlow f:
                return (people.SaveFlow(new PersonFlowForm(people.Flow(f.Id)?.Id, f.Name, f.About, false, f.When, f.Jobs), w.By, f.Id).Problem, null);
            case Role r:
                return (Role(w, key, r), null);
            default:
                return ("It is not something that can be imported.", null);
        }
    }

    // The categories the file uses that are not here yet.
    private string? Categories(IEnumerable<string> names)
    {
        foreach (var name in names.Except(scripts.Categories()).ToList())
        {
            if (scripts.Categories().Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return $"The script category {name} is written differently here.";
            }
            if (scripts.AddCategory(name) is { } problem)
            {
                return problem;
            }
        }
        return null;
    }

    private string? Script(DeviceScript s, string by)
    {
        if (Categories(s.Categories) is { } wrong)
        {
            return wrong;
        }
        var categories = s.Categories.Count > 0 ? s.Categories : null;
        var form = new ScriptForm(scripts.Find(s.Id)?.Id, s.Name, s.About, s.Language, s.Text, s.Minutes, categories);
        var (made, problem) = scripts.Save(form, by, s.Id);
        if (made is not null && made.Own != s.Own)
        {
            scripts.SetOwn(made.Id, s.Own);
        }
        return problem;
    }

    private async Task<(string?, string?)> Package(Work w, string key, DeviceApp a)
    {
        var was = apps.Find(a.Id);
        var its = w.C.File.Installers.Where(i => i.Package == a.Id).ToList();
        var note = (string?) null;
        if (its.Count > 0)
        {
            var old = was?.Path is { Length: > 0 } path ? path[..path.LastIndexOf('\\')] : null;
            if (old is null && w.Answer("share") is not { Count: > 0 })
            {
                return ("It needs the share for its installer.", null);
            }
            var into = old ?? $"{w.Answer("share")[0].TrimEnd('\\')}\\{Folders.Name(a.Name)}";
            if (its.All(i => i.Entry is null))
            {
                note = $"Copy {PlainText.Listed([.. its.Select(i => i.Name)])} to {into}. The file has no installers in it.";
            }
            else
            {
                into = await Installers(w.Import.File, its, into);
            }
            a.Path = its.FirstOrDefault(i => i.For == "path") is { } main ? $"{into}\\{main.Name}" : null;
            a.Files = [.. its.Where(i => i.For == "files").Select(i => $"{into}\\{i.Name}")];
            if (a.Detect is { Type: "script" } d && its.FirstOrDefault(i => i.For == "detect") is { } check)
            {
                a.Detect = d with { Value = $"{into}\\{check.Name}" };
            }
        }
        return (apps.Save(new AppForm(was?.Id, a.Name, a.Winget, a.Publisher, a.About, a.Category, a.Shows, a.Type, a.Version, a.Path, a.Framework, a.Switches, a.Command, a.Detect, a.TimeLimit, a.Codes, a.Restart, a.Uninstall, a.Steps, a.Files),
            w.By, a.Id).Problem, note);
    }

    // Copies a package's files to its folder on the share, or to a new one beside it when a different file has one of their names. Gives back the folder.
    private async Task<string> Installers(string file, IReadOnlyList<TemplateInstaller> its, string into)
    {
        await using var zip = await ZipFile.OpenReadAsync(file);
        var parts = its.Where(i => i.Entry is not null).Select(i => (i.Name, Entry: zip.GetEntry(i.Entry!)!)).ToList();
        var to = into;
        for (var n = 2; ; n++)
        {
            var free = true;
            foreach (var (name, entry) in parts)
            {
                free &= await Fits($"{to}\\{name}", entry);
            }
            if (free)
            {
                break;
            }
            if (n > 50)
            {
                throw new IOException($"{into} has other files with these names.");
            }
            to = $"{into} ({n})";
        }
        foreach (var (name, entry) in parts.Where(p => !share.Has($"{to}\\{p.Name}")))
        {
            await using var from = await entry.OpenAsync();
            await share.Put($"{to}\\{name}", target => Copy(from, target, entry.Length, CancellationToken.None));
        }
        return to;
    }

    // Whether the name is free, or taken by this very file.
    private async Task<bool> Fits(string path, ZipArchiveEntry entry)
    {
        if (!share.Has(path))
        {
            return true;
        }
        if (share.Look(path) is not { Problem: null } there || there.Size != entry.Length)
        {
            return false;
        }
        await using var a = share.Open(path);
        await using var b = await entry.OpenAsync();
        var (one, other) = (await SHA256.HashDataAsync(a), await SHA256.HashDataAsync(b));
        return one.SequenceEqual(other);
    }

    private string? Policy(Work w, DevicePolicy p)
    {
        if (!DevicePolicies.WatchModes.Contains(p.Watch) || !DevicePolicies.OfflineTimes.Contains(p.Offline) || !HelpRequests.PictureModes.Contains(p.Pictures) || p.Unlock is < 0 or > DevicePolicies.MostUnlock)
        {
            return "It has a setting this version does not have.";
        }
        var isNew = policies.Find(p.Id) is null;
        if (isNew && policies.Create(p.Name, policies.All()[0].Id, w.By, p.Id).Problem is { } problem)
        {
            return problem;
        }
        var (_, wrong) = policies.Change(p.Id, x =>
        {
            // Workflows only this company has stay as they are.
            x.NoWorkflows = [.. isNew ? [] : x.NoWorkflows.Where(id => w.C.File.Workflows.All(f => f.Id != id)), .. p.NoWorkflows];
            (x.Name, x.Watch, x.Offline, x.Help, x.Pictures, x.Unlock) = (p.Name, p.Watch, p.Offline, p.Help, p.Pictures, p.Unlock);
            return null;
        }, w.By);
        foreach (var g in w.C.File.GroupPolicies.Where(g => g.Value == p.Id && DeviceGroups.Rule(g.Key) is not null))
        {
            wrong ??= policies.Use(g.Key, p.Id);
        }
        clients.UnlockAfterDays = policies.LongestLock();
        return wrong;
    }

    private (string?, string?) Setup(Work w, Setup s)
    {
        var was = setups.Find(s.Id);
        var here = setups.Blocks();
        var blocks = s.Blocks.Select(id => w.C.File.Blocks.FirstOrDefault(b => b.Id == id)).OfType<SetupBlock>()
            .Select(b => new ImagingBlockForm(here.FirstOrDefault(x => string.Equals(x.Name, b.Name, StringComparison.OrdinalIgnoreCase))?.Id, b.Name, b.Steps)).ToList();
        var image = was?.Image ?? w.Answer("image").FirstOrDefault();
        var (made, problem) = imaging.Save(new ImagingSetupForm(was?.Id, s.Name, s.About, blocks, image), w.By, s.Id);
        return (problem, made is not null && made.Image is null && w.Asked("image", $"setup:{s.Id}").Any() ? "Select its Windows image under Imaging." : null);
    }

    private const string NoComputers = "Add its computers before you enable it.";

    private (string?, string?) OnComputers(Work w, string key, Job j)
    {
        var was = jobs.Find(j.Id);
        if (was is not null && w.Asked("computers", key).Any() && Jobs.Nowhere(j))
        {
            (j.Groups, j.Clients, j.If, j.IfText) = (was.Groups, was.Clients, was.If, was.IfText);
        }
        else if (j.Clients is not null)
        {
            j.Clients = was?.Clients ?? [];
        }
        for (var i = 0; i < j.Steps.Count; i++)
        {
            if (j.Steps[i] is { Kind: Jobs.Scan, Scan: { Targets.Count: 0 } scan })
            {
                scan.Targets = Ranges(was, j, i) is { Count: > 0 } its ? its : [.. w.Answer("ranges").Select(r => new ScanTarget { Cidr = r, Name = r })];
            }
        }
        if (was is not null && Jobs.Reimages(j.Steps) && workflows.Including(was.Id).FirstOrDefault(f => f.When != Workflows.Approved) is { } other)
        {
            return ($"The workflow {other.Name} runs this job. A job that reimages computers can only be in a workflow that starts when a computer is approved.", null);
        }
        var past = Past(j);
        var form = new JobForm
        {
            Id = was?.Id,
            Name = j.Name,
            About = j.About,
            On = false,
            Steps = j.Steps,
            All = RunsOn.Everywhere(j),
            Groups = j.Groups,
            Clients = j.Clients,
            If = j.If,
            IfText = j.IfText,
            When = past ? JobSchedule.Manual : j.When,
            At = j.At,
            Date = j.Date,
            Day = j.Day,
            MonthDay = j.MonthDay,
            Ends = j.Ends,
            Until = j.Until,
            Times = j.Times,
            Busy = j.Busy,
            Retry = j.Retry,
            Offline = j.Offline,
            Fails = j.Fails,
            Alert = j.Alert,
        };
        var (made, problem) = jobs.Save(form, w.By, j.Id);
        return (problem, made is null ? null : past ? "Its last day has passed. Set when it runs." : made.When != JobSchedule.Manual && Jobs.UsesComputers(made) && Jobs.Nowhere(made) ? NoComputers : null);
    }

    // Whether a job's one run or last day was before today, so its schedule can't be saved again.
    private bool Past(Job j)
    {
        var today = clock.GetLocalNow().DateTime;
        return (j.When == JobSchedule.Once && JobSchedule.Day(j.Date) is { } day && day + (JobSchedule.Time(j.At) ?? TimeSpan.Zero) <= today)
            || (JobSchedule.Repeats(j.When) && j.Ends == JobSchedule.OnDate && JobSchedule.Day(j.Until) is { } until && until < today.Date);
    }

    private (string?, string?) OnComputers(Work w, string key, Workflow f)
    {
        var was = workflows.Find(f.Id);
        if (was is not null && w.Asked("computers", key).Any() && Jobs.Nowhere(f))
        {
            (f.Groups, f.Clients, f.If, f.IfText) = (was.Groups, was.Clients, was.If, was.IfText);
        }
        else if (f.Clients is not null)
        {
            f.Clients = was?.Clients ?? [];
        }
        var form = new WorkflowForm
        {
            Id = was?.Id,
            Name = f.Name,
            About = f.About,
            On = false,
            When = f.When,
            Below = f.Below,
            Jobs = [.. f.Steps.Select(s => s.Job).OfType<string>()],
            All = RunsOn.Everywhere(f),
            Groups = f.Groups,
            Clients = f.Clients,
            If = f.If,
            IfText = f.IfText,
            Publish = true,
        };
        var (made, problem) = workflows.Save(form, w.By, f.Id);
        return (problem, made is not null && Jobs.Nowhere(made) ? NoComputers : null);
    }

    private string? Person(Work w, string key, PersonJob j)
    {
        var was = people.Job(j.Id);
        foreach (var (ask, p) in w.C.File.Asks.SelectMany(a => a.For.Where(p => p.Of == key && p is { Step: not null, Value: not null }).Select(p => (a.Key, p))))
        {
            var step = j.Steps[p.Step!.Value];
            // The fields the file kept, then this company's own: what it had before, or the answer.
            List<string> lines = [.. PersonSteps.Lines(step.Values.GetValueOrDefault(p.Value!)), .. Filled(w.C, p) is { Count: > 0 } had ? had : w.Answer(ask)];
            if (lines.Count > 0)
            {
                step.Values[p.Value!] = string.Join('\n', TemplateFiles.TakesMany(p.Value!) ? lines : lines.Take(1));
            }
        }
        foreach (var p in w.Asked("choices", key))
        {
            var field = j.Fields.First(f => f.Label == p.Name);
            var had = was?.Fields.FirstOrDefault(f => f.Label == p.Name)?.Choices.Where(TemplateFiles.Domain).ToList() ?? [];
            field.Choices.AddRange(had.Count > 0 ? had : w.Answer("choices"));
        }
        return people.SaveJob(new PersonJobForm(was?.Id, j.Name, j.About, j.Fields, j.Steps, j.Goon), w.By, j.Id).Problem;
    }

    private string? Role(Work w, string key, Role r)
    {
        var was = roles.Find(r.Id);
        var places = was?.Scope ?? [];
        if (places.Count == 0 && w.Asked("scope", key).Any())
        {
            places = [.. w.Answer("scope")];
            if (places.Count == 0)
            {
                return "It needs the OUs it works in. Without them it would work in every OU.";
            }
        }
        if (Categories(r.ScriptCategories.Keys) is { } wrong)
        {
            return wrong;
        }
        var (all, every, library) = (groups.All(), policies.All(), scripts.All());
        // What this company set for groups, policies and scripts of its own stays.
        static Dictionary<string, int> Both(IReadOnlyDictionary<string, int>? had, IReadOnlyDictionary<string, int> its, Func<string, bool> inFile, Func<string, bool> here)
        {
            var both = (had ?? new Dictionary<string, int>()).Where(l => !inFile(l.Key) && here(l.Key)).ToDictionary(l => l.Key, l => l.Value);
            foreach (var (id, level) in its.Where(l => here(l.Key)))
            {
                both[id] = level;
            }
            return both;
        }
        var levels = Both(was?.Levels, r.Levels, id => DeviceGroups.Rule(id) is not null || w.C.File.Groups.Any(g => g.Id == id), id => all.Any(g => g.Id == id));
        var rules = Both(was?.Policies, r.Policies, id => w.C.File.Policies.Any(p => p.Id == id), id => every.Any(p => p.Id == id));
        var own = Both(was?.ScriptOwn, r.ScriptOwn, id => BuiltInScripts.Is(id) || w.C.File.Scripts.Any(s => s.Id == id), id => library.Any(s => s.Id == id));
        var form = new RoleForm
        {
            Name = r.Name,
            About = r.About,
            Color = r.Color,
            Tier = r.Tier,
            Permissions = r.Permissions,
            Scope = places,
            Levels = levels,
            NewGroups = r.NewGroups,
            Policies = rules,
            NewPolicies = r.NewPolicies,
            ScriptCategories = r.ScriptCategories,
            ScriptDefault = r.ScriptDefault,
            ScriptOwn = own,
        };
        if (was is null && roles.Create(form, w.Who, r.Id).Problem is { } problem)
        {
            return problem;
        }
        var refused = roles.Change(r.Id, form, new(all, every, scripts.Categories(), library), w.Who);
        if (refused is not null && was is null)
        {
            roles.Delete(r.Id, w.Who);
        }
        return refused;
    }

    // What a job leaves to the company's own settings (Settings, Active Directory), filled in when it was open there.
    private async Task Settings(Work w, IReadOnlySet<string> its)
    {
        var ad = directory.State();
        async Task Set(string ask, Func<IReadOnlyList<string>, Task> set)
        {
            var places = w.C.File.Asks.Where(a => a.Key == ask).SelectMany(a => a.For).Where(p => p.Value is null && its.Contains(p.Of)).ToList();
            if (w.Answer(ask) is not { Count: > 0 } answer || places.Count == 0 || places.All(p => Answered(w.C, ask, p, ad)))
            {
                return;
            }
            try
            {
                await set(answer);
            }
            catch (Exception e) when (e is ToolProblem or IOException or InvalidOperationException or System.DirectoryServices.Protocols.DirectoryException)
            {
                lock (w.Import.Gate)
                {
                    w.Import.Problems.Add($"{TemplateFiles.Asks[ask]} was not saved. {e.Message}");
                }
            }
        }
        await Set("newou", a => directory.SetNewPlace("users", a[0], CancellationToken.None));
        await Set("leavers", a => directory.SetNewPlace("leavers", a[0], CancellationToken.None));
        await Set("member", a => directory.SetNewUserGroups(a, CancellationToken.None));
        await Set("archive", a =>
        {
            directory.SetArchiveShare(a[0]);
            return Task.CompletedTask;
        });
    }
}

/// <summary>Names of files and folders on a share that come from an imported file.</summary>
public static class Folders
{
    private const string Bad = "<>:\"/\\|?*";

    public static bool IsName(string name) => name.Length is > 0 and <= 120 && name.Trim('.', ' ').Length > 0 && !name.EndsWith('.') && !name.EndsWith(' ') && !name.Any(c => char.IsControl(c) || Bad.Contains(c));

    /// <summary>A folder's name made from a package's.</summary>
    public static string Name(string text)
    {
        var name = string.Concat(text.Where(c => !char.IsControl(c) && !Bad.Contains(c))).Trim(' ', '.');
        return name.Length == 0 ? "Package" : name[..Math.Min(name.Length, 60)].Trim(' ', '.');
    }
}
