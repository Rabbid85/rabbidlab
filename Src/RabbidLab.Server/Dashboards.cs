namespace RabbidLab.Server;

/// <summary>the parts of an Overview by name, from the top down. none of the three is the page's own layout</summary>
public class DashboardLayout
{
    public List<string>? Left { get; set; }
    public List<string>? Mid { get; set; }
    public List<string>? Right { get; set; }
}

/// <summary>somebody's own Overview, their note, and the dashboard they chose to see</summary>
public sealed class Dashboard : DashboardLayout
{
    public string? Note { get; set; }
    public string? Shown { get; set; }
}

/// <summary>only its owner changes it, the others can choose it when it's open</summary>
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
    /// <summary>by person, and by role for the one an administrator made for it (UserKeys.PersonOf)</summary>
    public Dictionary<string, Dashboard> People { get; set; } = [];
    public List<NamedDashboard> Named { get; set; } = [];
}

/// <summary>what the page saves. no Id is your own, "new" makes one with a name</summary>
public sealed record DashboardForm(
    List<string>? Left,
    List<string>? Mid,
    List<string>? Right,
    string? Id = null,
    string? Name = null,
    bool Open = false,
    string? Shown = null);

/// <summary>whose dashboards are asked for. their roles come from the highest down</summary>
public sealed record DashboardViewer(string Key, string Name, IReadOnlyList<(string Id, string Name)> Roles, bool IsPreview)
{
    public const string RolePrefix = "role:";

    public bool IsRole => Key.StartsWith(RolePrefix, StringComparison.Ordinal);
}

/// <summary>the dashboards of Overview (dashboards.json). what a part shows is up to the page</summary>
public sealed class Dashboards(DataFolder folder, Roles roles)
{
    /// <summary>every page of the sidebar with its parts. a test fails for a page without one</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Pages = new Dictionary<string, string[]>
    {
        ["overview"] = ["needs", "note"],
        ["activity"] = ["queue", "run", "news", "signins"],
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
        ["jobs"] = ["jobs", "next"],
        ["workflows"] = ["flows"],
        ["scripts"] = ["scripts"],
        ["wiki"] = ["wiki"],
        ["settings"] = ["updates", "roles", "reports"],
    };
    public static readonly IReadOnlySet<string> Parts = Pages.Values.SelectMany(parts => parts).ToHashSet();

    public const int LongestNote = 5000;
    public const int LongestName = 40;
    public const int MostNamed = 20;
    private const int LongestId = 80;
    private const string OwnId = "me";
    private const string NewId = "new";
    private const string NotFound = "Dashboard not found. It may have been deleted.";

    private readonly JsonFile<DashboardsFile> file = folder.Json<DashboardsFile>("dashboards.json", JsonStyle.Compact);

    // --- reading ---
    /// <summary>every dashboard they can choose, which one Overview shows, and their note</summary>
    public object For(DashboardViewer viewer)
    {
        var known = roles.Known();
        var saved = file.Read();
        var own = saved.People.GetValueOrDefault(viewer.Key);
        var forRoles = MadeForRoles(saved, viewer);
        var named = saved.Named
            .Where(board => board.Owner == viewer.Key || (board.Open && known.Contains(board.Owner)))
            .OrderBy(board => board.Owner != viewer.Key)
            .ThenBy(board => board.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<object> boards =
        [
            new
            {
                id = OwnId,
                name = viewer.IsRole ? viewer.Name : null,
                kind = viewer.IsRole ? "role" : "own",
                edit = true,
                layout = LayoutOf(own),
            },
            .. forRoles.Select(role => new
            {
                id = role.Id,
                name = role.Name,
                kind = "role",
                edit = false,
                layout = LayoutOf(role.Board),
            }),
            .. named.Select(board => new
            {
                id = board.Id,
                name = board.Name,
                kind = "named",
                edit = board.Owner == viewer.Key,
                by = board.By,
                open = board.Open,
                layout = LayoutOf(board),
            }),
        ];

        var usual = own?.Mid is null && forRoles.Count > 0 ? forRoles[0].Id : OwnId;
        string[] ids = [OwnId, .. forRoles.Select(role => role.Id), .. named.Select(board => board.Id)];
        return new
        {
            boards,
            shown = own?.Shown is { } chosen && ids.Contains(chosen) ? chosen : usual,
            note = viewer.IsPreview ? null : own?.Note ?? "",
        };
    }

    // previewing a role, its dashboard is the one to change
    private static List<(string Id, string Name, Dashboard Board)> MadeForRoles(DashboardsFile saved, DashboardViewer viewer)
    {
        List<(string Id, string Name, Dashboard Board)> made = [];
        if (viewer.IsRole)
        {
            return made;
        }
        foreach (var (id, name) in viewer.Roles)
        {
            var key = DashboardViewer.RolePrefix + id;
            if (saved.People.GetValueOrDefault(key) is { Mid: not null } board)
            {
                made.Add((key, name, board));
            }
        }
        return made;
    }

    private static object? LayoutOf(DashboardLayout? board) =>
        board?.Mid is null ? null : new { left = board.Left ?? [], mid = board.Mid, right = board.Right ?? [] };

    // --- changing ---
    /// <summary>saves their own dashboard or one they made, or makes a new one. returns its id</summary>
    public string Save(DashboardViewer viewer, DashboardForm form)
    {
        CheckParts(form);
        if (form.Id is null or OwnId)
        {
            Change(viewer.Key, own => Arrange(own, form));
            return OwnId;
        }

        var name = CheckName(form.Name);
        return Change(saved => SaveNamed(saved, viewer, form, name));
    }

    private static void CheckParts(DashboardForm form)
    {
        List<string?> parts = [.. form.Left ?? [], .. form.Mid ?? [], .. form.Right ?? []];
        if (parts.Any(part => part is null || !Parts.Contains(part)) || parts.Distinct().Count() != parts.Count)
        {
            throw new ToolProblem("Overview cannot be arranged that way. Refresh the page and try again.");
        }
    }

    private static string CheckName(string? text)
    {
        var name = text?.Trim() ?? "";
        if (name.Length is 0 or > LongestName || name.Any(char.IsControl))
        {
            throw new ToolProblem($"Enter a name of up to {LongestName} characters.");
        }
        return name;
    }

    private static string SaveNamed(DashboardsFile saved, DashboardViewer viewer, DashboardForm form, string name)
    {
        var theirs = saved.Named.Where(board => board.Owner == viewer.Key).ToList();
        if (theirs.Any(board => board.Id != form.Id && board.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ToolProblem($"A dashboard named {name} already exists.");
        }

        var isNew = form.Id == NewId;
        if (!isNew && theirs.All(board => board.Id != form.Id))
        {
            throw new ToolProblem(NotFound);
        }
        if (isNew && viewer.IsRole)
        {
            throw new ToolProblem("A role has one dashboard.");
        }
        if (isNew && theirs.Count >= MostNamed)
        {
            throw new ToolProblem($"You can have up to {MostNamed} dashboards.");
        }

        var board = new NamedDashboard
        {
            Id = isNew ? Ids.New() : form.Id!,
            Name = name,
            Owner = viewer.Key,
            By = viewer.Name,
            Open = form.Open,
        };
        Arrange(board, form);
        saved.Named = [.. saved.Named.Where(other => other.Id != board.Id), board];
        return board.Id;
    }

    /// <summary>deletes one they made and returns its name. whoever had chosen it is back on their own</summary>
    public string Delete(DashboardViewer viewer, string id) => Change(saved =>
    {
        var board = saved.Named.Find(other => other.Id == id && other.Owner == viewer.Key) ?? throw new ToolProblem(NotFound);
        saved.Named = [.. saved.Named.Where(other => other != board)];
        return board.Name;
    });

    public void Choose(string person, string? id) =>
        Change(person, own => own.Shown = id is { Length: > 0 and <= LongestId } ? id : null);

    /// <summary>puts a layout on their own dashboard and shows them that one. returns what they had, for Undo</summary>
    public object Copy(DashboardViewer viewer, DashboardForm form)
    {
        lock (file.Gate)
        {
            var before = file.Read().People.GetValueOrDefault(viewer.Key);
            Save(viewer, form with { Id = null });
            Choose(viewer.Key, form.Shown ?? OwnId);
            return new { left = before?.Left, mid = before?.Mid, right = before?.Right, shown = before?.Shown ?? "" };
        }
    }

    public void SaveNote(string person, string? note)
    {
        if (note?.Length > LongestNote)
        {
            throw new ToolProblem($"A note can have up to {LongestNote} characters.");
        }
        Change(person, own => own.Note = PlainText.Trimmed(note));
    }

    // nothing at all is Start over: the page's own layout
    private static void Arrange(DashboardLayout board, DashboardForm form)
    {
        var isEmpty = form is { Left: null, Mid: null, Right: null };
        board.Left = isEmpty ? null : form.Left ?? [];
        board.Mid = isEmpty ? null : form.Mid ?? [];
        board.Right = isEmpty ? null : form.Right ?? [];
    }

    private void Change(string person, Action<Dashboard> change) => Change(saved =>
    {
        var before = saved.People.GetValueOrDefault(person);
        var own = new Dashboard
        {
            Left = before?.Left,
            Mid = before?.Mid,
            Right = before?.Right,
            Note = before?.Note,
            Shown = before?.Shown,
        };
        change(own);
        saved.People = new(saved.People) { [person] = own };
        return person;
    });

    // changes a copy, somebody may be reading the one in memory
    private string Change(Func<DashboardsFile, string> change)
    {
        lock (file.Gate)
        {
            var before = file.Read();
            var next = new DashboardsFile { People = before.People, Named = before.Named };
            var answer = change(next);
            file.Save(next);
            return answer;
        }
    }
}
