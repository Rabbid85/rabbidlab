using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>What a company template can hold, and the file it exports: a zip with setup.json and, unless left out, the installers of its packages. Whoever made something, the computers and everything
/// of this domain are taken out, and become questions for the next company.</summary>
public sealed partial class TemplateFiles(Jobs jobs, Workflows workflows, PersonJobs people, DeviceScripts scripts, DeviceApps apps, SoftwareGroups swgroups, SetupStore setups, Images images,
    DevicePolicies policies, DeviceGroups groups, Roles roles, Alerts alerts, InstallerShare share, TimeProvider clock)
{
    public const string Extension = ".rabbidlab";

    /// <summary>What a company is asked for, in the order it is asked.</summary>
    public static readonly IReadOnlyDictionary<string, string> Asks = new Dictionary<string, string>
    {
        ["newou"] = "OU for new users",
        ["member"] = "Groups every new user joins",
        ["leavers"] = "OU for offboarded users",
        ["archive"] = "Share for archived home folders",
        ["moveou"] = "OU that jobs move users to",
        ["groups"] = "Groups that jobs add users to",
        ["keep"] = "Groups that jobs keep users in",
        ["people"] = "People that jobs email or set as manager",
        ["like"] = "User that new users are copied from",
        ["home"] = "Share for home folders",
        ["company"] = "Company name",
        ["choices"] = "OUs and groups to choose from in a job",
        ["computers"] = "Computers that jobs and workflows name one by one",
        ["ranges"] = "Network ranges to scan",
        ["share"] = "Share for the installers",
        ["image"] = "Windows image to install",
        ["scope"] = "OUs that a role works in",
        ["alerts"] = "Who gets the alerts",
    };

    // The values of a person job's steps that belong to this company, and the question each becomes.
    private static readonly Dictionary<string, string> Ours = new()
    {
        ["create.ou"] = "newou", ["create.template"] = "like", ["move.ou"] = "moveou", ["groups.groups"] = "groups", ["ungroup.keep"] = "keep", ["manager.manager"] = "people", ["reports.to"] = "people",
        ["email.to"] = "people", ["home.path"] = "home", ["archive.to"] = "archive", ["props.company"] = "company",
    };

    private static readonly Dictionary<string, string> Starts = new()
    {
        [Workflows.Approved] = "When a new computer is approved", [Workflows.Online] = "When a computer comes back online", [Workflows.NeedsUpdates] = "When a computer is missing updates",
        [Workflows.NeedsRestart] = "When a computer needs a restart", [PersonJobs.First] = "When a new user starts", [PersonJobs.Last] = "When a user is offboarded", [PersonJobs.Hand] = "When someone runs it on a user",
    };

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    [GeneratedRegex(@"^\{[^{}]+\}$")]
    private static partial Regex OnlyAField();

    internal static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Json), Json)!;

    private static bool Four(string group) => DeviceGroups.Rule(group) is not null;

    public static string StartOf(string when, int below) => when == Workflows.LowDisk ? $"When free space on C: is below {below}%" : Starts.GetValueOrDefault(when, "");

    public static string Later(int days) => days == 0 ? "" : days == 1 ? " a day later" : $" {days} days later";

    public static string TypeOf(DeviceApp a) => a.Type switch { DeviceApps.Msi => "MSI", DeviceApps.Exe => "EXE", DeviceApps.Script => "PowerShell script", _ => $"winget package {a.Winget}" };

    public static IReadOnlyList<string> TimesOf(AlertType t) =>
        [t.After == 0 ? "Right away" : $"After {t.After} minutes", t.Again == 0 ? "Not sent again" : $"Again every {(t.Again >= 1440 ? "day" : t.Again == 60 ? "hour" : $"{t.Again / 60} hours")}"];

    // Everything made here as it is, with nothing taken out: what needs what is read from it.
    private TemplateContents Raw() => new()
    {
        Jobs = [.. jobs.All()], PersonJobs = people.Jobs(), Workflows = [.. workflows.All()], PersonWorkflows = people.Flows(), Scripts = [.. scripts.All().Where(s => !s.BuiltIn)], Packages = [.. apps.All().Where(a => !a.BuiltIn)],
        SoftwareGroups = [.. swgroups.All()], Blocks = [.. setups.Blocks()], Setups = [.. setups.All()], Policies = [.. policies.All()], Groups = [.. groups.All().Where(g => !Four(g.Id))], GroupPolicies = new(policies.Uses()),
        Roles = [.. roles.Made()], AlertTypes = alerts.Types(),
    };

    /// <summary>Everything made here that a template can hold. What Rabbid Lab comes with is at every company already.</summary>
    public IReadOnlyList<TemplateThing> Things()
    {
        List<TemplateThing> all = [];
        var c = new TemplateContents();
        var raw = Raw();
        void Add(string kind, string key, string name, IEnumerable<string> lines, object item, string? by, DateTime? changed) =>
            all.Add(new TemplateThing(key, kind, name, [.. lines], TemplateView.Needs(raw, item), [.. Asks.Keys.Where(a => c.Asks.Any(q => q.Key == a && q.For.Any(p => p.Of == key)))], by, changed));

        foreach (var j in jobs.All())
        {
            Take(c, j);
            Add("job", $"job:{j.Id}", j.Name, j.Steps.Select(jobs.Title), j, j.By, j.Changed);
        }
        foreach (var j in people.Jobs())
        {
            Take(c, j);
            Add("job", $"pjob:{j.Id}", j.Name, j.Steps.Select(s => PersonSteps.Sentence(s)), j, j.By, j.Changed);
        }
        foreach (var w in workflows.All())
        {
            Take(c, w);
            Add("flow", $"flow:{w.Id}", w.Name, [StartOf(w.When, w.Below), .. workflows.JobNames(w.Steps).Select(n => $"Runs {n}")], w, w.By, w.Changed);
        }
        var personJobs = people.Jobs();
        foreach (var w in people.Flows())
        {
            var its = w.Jobs.Select(j => (j.Days, Job: personJobs.FirstOrDefault(x => x.Id == j.Job))).Where(j => j.Job is not null).ToList();
            Add("flow", $"pflow:{w.Id}", w.Name, [StartOf(w.When, 0), .. its.Select(j => $"Runs {j.Job!.Name}{Later(j.Days)}")], w, w.By, w.Changed);
        }
        foreach (var s in scripts.All().Where(s => !s.BuiltIn))
        {
            Add("script", $"script:{s.Id}", s.Name, [s.Language == DeviceScripts.Command ? "Command" : "PowerShell", .. s.About is null ? Array.Empty<string>() : [s.About]], s, s.By, s.Changed);
        }
        foreach (var a in apps.All().Where(a => !a.BuiltIn))
        {
            Take(c, a, false);
            Add("app", $"app:{a.Id}", a.Name, [TypeOf(a), .. a.About is null ? Array.Empty<string>() : [a.About]], a, a.By, a.Changed);
        }
        foreach (var g in swgroups.All())
        {
            Add("swgroup", $"swgroup:{g.Id}", g.Name, g.Apps.Select(id => apps.Find(id)?.Name).OfType<string>(), g, g.By, g.Changed);
        }
        foreach (var s in setups.All())
        {
            Take(c, s);
            Add("setup", $"setup:{s.Id}", s.Name, setups.Steps(s).Select(jobs.Title), s, s.By, s.Changed);
        }
        foreach (var p in policies.All())
        {
            Add("policy", $"policy:{p.Id}", p.Name, [p.Offline == 0 ? "No alert when a computer stops checking in" : $"Alert when a computer has not checked in for {p.Offline} minutes",
                p.Watch switch { DevicePolicies.WatchEnd => "Watched programs are blocked", DevicePolicies.WatchReport => "Watched programs are reported", _ => "Watched programs are not looked for" },
                p.Help ? "Shows Ask IT for help" : "Does not show Ask IT for help"], p, p.By, p.Changed);
        }
        foreach (var g in groups.All().Where(g => !Four(g.Id)))
        {
            Add("group", $"group:{g.Id}", g.Name, [groups.Find(g.Parent) is { } up ? $"Inside {up.Name}" : "Not inside another group", .. policies.Find(raw.GroupPolicies.GetValueOrDefault(g.Id)) is { } p ? [$"Uses the device policy {p.Name}"] : Array.Empty<string>()], g, g.By, g.Made);
        }
        foreach (var r in roles.Made())
        {
            Take(c, r);
            Add("role", $"role:{r.Id}", r.Name, [.. r.About.Length == 0 ? Array.Empty<string>() : [r.About], .. Permissions.Parts.Where(p => p.Actions.Any(a => r.Permissions.Contains(a.Key))).Select(p => p.Name)], r, null, null);
        }
        foreach (var t in alerts.Types())
        {
            Take(c, t);
            Add("alert", $"alert:{t.Id}", t.Name, TimesOf(t), t, null, null);
        }
        return all;
    }

    /// <summary>The keys picked, with everything those need all the way down.</summary>
    public static IReadOnlySet<string> With(IEnumerable<string> picks, IReadOnlyList<TemplateThing> things)
    {
        var by = things.ToDictionary(t => t.Key);
        HashSet<string> got = [];
        Stack<string> left = new(picks);
        while (left.TryPop(out var key))
        {
            if (by.TryGetValue(key, out var thing) && got.Add(key))
            {
                foreach (var use in thing.Uses)
                {
                    left.Push(use);
                }
            }
        }
        return got;
    }

    /// <summary>setup.json for these keys. installers: whether the packages' files go in the zip.</summary>
    public TemplateContents Make(CompanyTemplate template, bool installers)
    {
        var c = Of(With(template.Picks, Things()), installers);
        (c.Name, c.About) = (template.Name, template.About);
        return c;
    }

    /// <summary>These things as a file has them: without who made them, and without what is this company's.</summary>
    public TemplateContents Of(IReadOnlySet<string> keys, bool installers)
    {
        bool In(string kind, string id) => keys.Contains($"{kind}:{id}");
        var c = new TemplateContents { Version = Product.Version, Made = clock.GetUtcNow().UtcDateTime };
        foreach (var j in jobs.All().Where(j => In("job", j.Id)))
        {
            c.Jobs.Add(Take(c, j));
        }
        foreach (var j in people.Jobs().Where(j => In("pjob", j.Id)))
        {
            c.PersonJobs.Add(Take(c, j));
        }
        foreach (var w in workflows.All().Where(w => In("flow", w.Id)))
        {
            c.Workflows.Add(Take(c, w));
        }
        foreach (var w in people.Flows().Where(w => In("pflow", w.Id)))
        {
            (w.By, w.Jobs) = (null, [.. w.Jobs.Where(j => In("pjob", j.Job))]);
            c.PersonWorkflows.Add(w);
        }
        foreach (var s in scripts.All().Where(s => !s.BuiltIn && In("script", s.Id)).Select(Copy))
        {
            s.By = null;
            c.Scripts.Add(s);
        }
        foreach (var a in apps.All().Where(a => !a.BuiltIn && In("app", a.Id)))
        {
            c.Packages.Add(Take(c, a, installers));
        }
        foreach (var g in swgroups.All().Where(g => In("swgroup", g.Id)).Select(Copy))
        {
            (g.By, g.Apps) = (null, [.. g.Apps.Where(id => apps.Find(id) is not null)]);
            c.SoftwareGroups.Add(g);
        }
        foreach (var s in setups.All().Where(s => In("setup", s.Id)))
        {
            c.Setups.Add(Take(c, s));
        }
        foreach (var b in setups.Blocks().Where(b => c.Setups.Any(s => s.Blocks.Contains(b.Id))).Select(Copy))
        {
            b.By = null;
            c.Blocks.Add(b);
        }
        foreach (var g in groups.All().Where(g => !Four(g.Id) && In("group", g.Id)).Select(Copy))
        {
            g.By = null;
            c.Groups.Add(g);
        }
        foreach (var p in policies.All().Where(p => In("policy", p.Id)))
        {
            (p.By, p.NoWorkflows) = (null, [.. p.NoWorkflows.Where(id => In("flow", id))]);
            c.Policies.Add(p);
        }
        bool Has(string group) => Four(group) || In("group", group);
        c.GroupPolicies = policies.Uses().Where(u => Has(u.Key) && In("policy", u.Value)).ToDictionary(u => u.Key, u => u.Value);
        foreach (var r in roles.Made().Where(r => In("role", r.Id)))
        {
            var role = Take(c, r);
            role.Levels = role.Levels.Where(l => Has(l.Key)).ToDictionary(l => l.Key, l => l.Value);
            role.Policies = role.Policies.Where(p => In("policy", p.Key)).ToDictionary(p => p.Key, p => p.Value);
            role.ScriptOwn = role.ScriptOwn.Where(s => BuiltInScripts.Is(s.Key) || In("script", s.Key)).ToDictionary(s => s.Key, s => s.Value);
            c.Roles.Add(role);
        }
        foreach (var t in alerts.Types().Where(t => In("alert", t.Id)))
        {
            c.AlertTypes.Add(Take(c, t));
        }
        var order = Asks.Keys.ToList();
        c.Asks = [.. c.Asks.OrderBy(a => order.IndexOf(a.Key))];
        return c;
    }

    // --- Taking out what is this company's ---

    private static void Ask(TemplateContents c, string key, TemplatePlace place)
    {
        var q = c.Asks.FirstOrDefault(a => a.Key == key);
        if (q is null)
        {
            c.Asks.Add(q = new TemplateQuestion(key, Asks[key], []));
        }
        q.For.Add(place);
    }

    // The computers added one by one, and a name to match that is one computer's whole name.
    private static (List<string>? Clients, string? IfText) NoComputers(TemplateContents c, string key, IRunsOn on)
    {
        var one = on.If == RunsOn.NameLike && on.IfText is { } text && !text.Contains('*') && !text.Contains('?');
        if (one || on.Clients is { Count: > 0 })
        {
            Ask(c, "computers", new TemplatePlace(key));
        }
        return (on.Clients is null ? null : [], one ? null : on.IfText);
    }

    private Job Take(TemplateContents c, Job from)
    {
        var j = Copy(from);
        var key = $"job:{j.Id}";
        (j.Clients, j.IfText) = NoComputers(c, key, from);
        j.Groups = from.Groups is null ? null : [.. from.Groups.Where(id => groups.Find(id) is not null)];
        (j.By, j.Runs, j.LastSlot, j.Skips) = (null, 0, null, []);
        for (var i = 0; i < j.Steps.Count; i++)
        {
            if (j.Steps[i].Scan is { } scan)
            {
                scan.Targets = [];
                Ask(c, "ranges", new TemplatePlace(key, i));
            }
        }
        return j;
    }

    private Workflow Take(TemplateContents c, Workflow from)
    {
        var w = Copy(from);
        (w.Clients, w.IfText) = NoComputers(c, $"flow:{w.Id}", from);
        w.Groups = from.Groups is null ? null : [.. from.Groups.Where(id => groups.Find(id) is not null)];
        (w.By, w.LastRun, w.LastJobRun, w.Draft) = (null, null, null, null);
        return w;
    }

    private static PersonJob Take(TemplateContents c, PersonJob from)
    {
        var j = Copy(from);
        j.By = null;
        var key = $"pjob:{j.Id}";
        foreach (var f in j.Fields.Where(f => f.Choices.Any(Domain)))
        {
            f.Choices.RemoveAll(Domain);
            Ask(c, "choices", new TemplatePlace(key, Name: f.Label));
        }
        for (var i = 0; i < j.Steps.Count; i++)
        {
            var s = j.Steps[i];
            foreach (var (value, text) in s.Values.ToList())
            {
                // {Manager} and {Start date} stay: they are filled in for each person anyway.
                if (Ours.GetValueOrDefault($"{s.Kind}.{value}") is not { } ask || PersonSteps.Lines(text) is not { Length: > 0 } lines || lines.All(l => OnlyAField().IsMatch(l)))
                {
                    continue;
                }
                var kept = lines.Where(l => OnlyAField().IsMatch(l)).ToList();
                if (kept.Count > 0)
                {
                    s.Values[value] = string.Join('\n', kept);
                }
                else
                {
                    s.Values.Remove(value);
                }
                Ask(c, ask, new TemplatePlace(key, i, value));
            }
            // Left open, these use the company's own settings (Settings, Active Directory).
            bool Open(string value) => string.IsNullOrWhiteSpace(from.Steps[i].Values.GetValueOrDefault(value));
            if (s.Kind == "create")
            {
                Ask(c, "member", new TemplatePlace(key, i));
            }
            if (s.Kind == "create" && Open("ou"))
            {
                Ask(c, "newou", new TemplatePlace(key, i));
            }
            if (s.Kind == "move" && Open("ou"))
            {
                Ask(c, "leavers", new TemplatePlace(key, i));
            }
            if (s.Kind == "archive" && Open("to"))
            {
                Ask(c, "archive", new TemplatePlace(key, i));
            }
        }
        return j;
    }

    /// <summary>Whether a line is only a {Field}, which is filled in for each person and so stays in the file.</summary>
    internal static bool OnlyField(string line) => OnlyAField().IsMatch(line);

    /// <summary>Whether a value of a step holds one line for each group.</summary>
    internal static bool TakesMany(string value) => value is "groups" or "keep";

    /// <summary>Whether a question from a file is about a place that is in it.</summary>
    internal static bool Fits(TemplateContents c, string ask, TemplatePlace p)
    {
        var item = TemplateView.Items(c).FirstOrDefault(i => i.Key == p.Of).Item;
        return item switch
        {
            PersonJob j when ask == "choices" => j.Fields.Count(f => f.Label == p.Name) == 1,
            PersonJob j => p.Step is { } at && at >= 0 && at < j.Steps.Count && (p.Value is null ? ask is "newou" or "member" or "leavers" or "archive" : Ours.GetValueOrDefault($"{j.Steps[at].Kind}.{p.Value}") == ask),
            Job j when ask == "ranges" => p.Step is { } at && at >= 0 && at < j.Steps.Count && j.Steps[at].Scan is not null,
            Job or Workflow => ask == "computers",
            DeviceApp => ask == "share",
            Setup => ask == "image",
            Role => ask == "scope",
            AlertType => ask == "alerts",
            _ => false,
        };
    }

    internal static bool Domain(string text) => PersonSteps.IsDn(text) || text.TrimStart().StartsWith(@"\\", StringComparison.Ordinal);

    private static DeviceApp Take(TemplateContents c, DeviceApp from, bool installers)
    {
        var a = Copy(from);
        a.By = null;
        var its = InstallersOf(from).Select(f => new TemplateInstaller(a.Id, f.For, Path(f.Path), installers ? $"installers/{a.Id}/{f.For}/{Path(f.Path)}" : null)).ToList();
        if (its.Count > 0)
        {
            c.Installers.AddRange(its);
            Ask(c, "share", new TemplatePlace($"app:{a.Id}"));
        }
        (a.Path, a.Files) = (null, null);
        if (a.Detect is { Type: "script" } d)
        {
            a.Detect = d with { Value = Path(d.Value) };
        }
        return a;
        static string Path(string share) => share[(share.LastIndexOf('\\') + 1)..];
    }

    /// <summary>The files on a share a package is made of.</summary>
    public static IEnumerable<(string For, string Path)> InstallersOf(DeviceApp a)
    {
        if (a.Type == DeviceApps.Winget)
        {
            yield break;
        }
        if (a.Path is { Length: > 0 } path)
        {
            yield return ("path", path);
        }
        foreach (var file in a.Files ?? [])
        {
            yield return ("files", file);
        }
        if (a.Detect is { Type: "script" } detect)
        {
            yield return ("detect", detect.Value);
        }
    }

    private Setup Take(TemplateContents c, Setup from)
    {
        var s = Copy(from);
        s.By = null;
        if (!string.IsNullOrEmpty(s.Image))
        {
            Ask(c, "image", new TemplatePlace($"setup:{s.Id}", Name: images.Find(s.Image)?.Name));
            s.Image = null;
        }
        return s;
    }

    private static Role Take(TemplateContents c, Role r)
    {
        r.Members = [];
        if (r.Scope.Count > 0)
        {
            // No OUs would mean every OU, so an import has to ask before it makes the role.
            Ask(c, "scope", new TemplatePlace($"role:{r.Id}"));
            r.Scope = [];
        }
        return r;
    }

    private static AlertType Take(TemplateContents c, AlertType t)
    {
        if (t.To.Count > 0)
        {
            Ask(c, "alerts", new TemplatePlace($"alert:{t.Id}"));
            t.To = [];
        }
        return t;
    }

    // --- The file ---

    /// <summary>Each package's files in a template, with their size or why the server can't read them.</summary>
    public IReadOnlyList<(DeviceApp App, long Size, string? Problem)> Installers(CompanyTemplate template)
    {
        var keys = With(template.Picks, Things());
        return [.. apps.All().Where(a => !a.BuiltIn && keys.Contains($"app:{a.Id}") && InstallersOf(a).Any()).Select(a =>
        {
            var its = InstallersOf(a).Select(f => share.Look(f.Path)).ToList();
            return (a, its.Sum(f => f.Size), its.FirstOrDefault(f => f.Problem is not null).Problem);
        })];
    }

    /// <summary>A name for the file, without what Windows doesn't allow in one.</summary>
    public static string FileName(string? asked, string otherwise)
    {
        var bad = "<>:\"/\\|?*";
        var name = string.Concat((asked ?? "").Where(ch => !char.IsControl(ch) && !bad.Contains(ch))).Trim();
        if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^Extension.Length];
        }
        name = name.Trim(' ', '.');
        return name.Length > 0 ? name[..Math.Min(name.Length, CompanyTemplates.MaxName)] + Extension : otherwise.Length > 0 ? FileName(otherwise, "") : "Template" + Extension;
    }

    /// <summary>Writes the zip as it goes, so installers of any size never sit in memory.</summary>
    public async Task Write(TemplateContents c, Stream to, CancellationToken stop)
    {
        await using var zip = await ZipArchive.CreateAsync(to, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, stop);
        await using (var setup = await zip.CreateEntry("setup.json").OpenAsync(stop))
        {
            await JsonSerializer.SerializeAsync(setup, c, Json, stop);
        }
        foreach (var app in c.Installers.Where(i => i.Entry is not null).GroupBy(i => i.Package))
        {
            var files = InstallersOf(apps.Find(app.Key) ?? throw new IOException("A package was deleted during the export.")).ToList();
            foreach (var i in app)
            {
                var from = files.FirstOrDefault(f => f.For == i.For && f.Path.EndsWith("\\" + i.Name, StringComparison.Ordinal)).Path ?? throw new IOException("A package was changed during the export.");
                if (share.Look(from).Problem is { } problem)
                {
                    throw new IOException(problem);
                }
                await using var read = share.Open(from);
                await using var entry = await zip.CreateEntry(i.Entry!, CompressionLevel.NoCompression).OpenAsync(stop); // installers are packed already
                await read.CopyToAsync(entry, stop);
            }
        }
    }
}
