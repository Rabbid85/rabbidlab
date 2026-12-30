using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>a note on a computer, an AD object or a GPO</summary>
public sealed class Note
{
    public string Id { get; set; } = "";

    /// <summary>seat:{client id}, ad:{SID} or gpo:{GPO id}</summary>
    public string On { get; set; } = "";

    /// <summary>html, only the few tags the editor makes</summary>
    public string Text { get; set; } = "";

    public string By { get; set; } = "";
    public DateTime At { get; set; }
    public DateTime? Changed { get; set; }
}

public sealed class NotesFile
{
    public List<Note> Notes { get; set; } = [];
}

public sealed record NoteForm(string? On, string? Text, string? Name = null);

/// <summary>who may see what a note is on, and who may delete anyone's note there</summary>
public sealed record NotePermissions(string See, string DeleteAny);

/// <summary>all the notes, kept in notes.json</summary>
public sealed partial class Notes(DataFolder folder, TimeProvider clock)
{
    public const int MaxText = 10_000;
    public const int MaxOnOne = 300;
    public const int MaxAll = 20_000;

    public const string Computer = "seat:";
    private const string DirectoryObject = "ad:";

    public const string NotSupported = "Notes are not supported on this item.";
    private const string BadFormatting = "The note contains formatting that is not supported.";
    public const string Gone = "Note not found. It may have been deleted.";

    private static readonly HashSet<string> Tags =
        ["b", "i", "u", "s", "code", "pre", "blockquote", "ul", "ol", "li", "br", "p", "div", "h3", "a"];

    private readonly JsonFile<NotesFile> file = folder.Json<NotesFile>("notes.json", JsonStyle.Indented);

    [GeneratedRegex(@"^(seat|ad|gpo):[A-Za-z0-9{}.-]{1,100}$")]
    private static partial Regex OnShape();

    [GeneratedRegex(@"<(?<close>/?)(?<name>[a-zA-Z0-9]+)(?<rest>[^<>]*)>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<[^>]*>|&nbsp;")]
    private static partial Regex TagOrSpace();

    [GeneratedRegex(@"^ href=""(https?://|mailto:)[^""<>]*""$")]
    private static partial Regex Href();

    public static bool Fits(string? on) => on is not null && OnShape().IsMatch(on);

    public static NotePermissions PermissionsFor(string on)
    {
        if (on.StartsWith(Computer, StringComparison.Ordinal))
        {
            return new NotePermissions(Permissions.SeatsView, Permissions.SeatsActions);
        }

        return on.StartsWith(DirectoryObject, StringComparison.Ordinal)
            ? new NotePermissions(Permissions.AdView, Permissions.AdChange)
            : new NotePermissions(Permissions.GpoView, Permissions.GpoChange);
    }

    /// <summary>where it goes in the activity log</summary>
    public static string Area(string on) => on.StartsWith(Computer, StringComparison.Ordinal) ? "clients" : "users";

    /// <summary>what's wrong with the text, null when it's fine. Everyone else's browser shows this html, so be strict</summary>
    public static string? BadText(string? text)
    {
        if (text is null || string.IsNullOrWhiteSpace(TagOrSpace().Replace(text, "")))
        {
            return "Enter the note text.";
        }

        if (text.Length > MaxText)
        {
            return $"Notes can be up to {MaxText:N0} characters.";
        }

        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
        {
            return "The note contains characters that are not allowed.";
        }

        if (!Tag().Matches(text).All(IsAllowed))
        {
            return BadFormatting;
        }

        // a real < in the text comes in as &lt;
        return Tag().Replace(text, "").IndexOfAny(['<', '>']) >= 0 ? BadFormatting : null;
    }

    private static bool IsAllowed(Match tag)
    {
        var name = tag.Groups["name"].Value.ToLowerInvariant();
        var rest = tag.Groups["rest"].Value;
        if (!Tags.Contains(name))
        {
            return false;
        }

        var isOpeningLink = name == "a" && tag.Groups["close"].Length == 0;
        return rest.Length == 0 || (isOpeningLink && Href().IsMatch(rest));
    }

    /// <summary>the notes on one thing, newest first</summary>
    public IReadOnlyList<Note> On(string on)
    {
        lock (file.Gate)
        {
            return [.. file.Read().Notes.Where(n => n.On == on).OrderByDescending(n => n.At)];
        }
    }

    public Note? Find(string id)
    {
        lock (file.Gate)
        {
            return file.Read().Notes.Find(n => n.Id == id);
        }
    }

    public (Note? Note, string? Problem) Add(string on, string? text, string by)
    {
        var problem = Fits(on) ? BadText(text) : NotSupported;
        if (problem is not null)
        {
            return (null, problem);
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Notes.Count(n => n.On == on) >= MaxOnOne)
            {
                return (null, $"This item has the maximum of {MaxOnOne} notes. Delete some first.");
            }

            if (saved.Notes.Count >= MaxAll)
            {
                return (null, $"The maximum of {MaxAll:N0} notes has been reached. Delete some first.");
            }

            var note = new Note
            {
                Id = Ids.New(),
                On = on,
                Text = text!,
                By = by,
                At = clock.GetUtcNow().UtcDateTime,
            };
            saved.Notes.Add(note);
            file.Save(saved);
            return (note, null);
        }
    }

    public (Note? Note, string? Problem) Change(string id, string? text)
    {
        if (BadText(text) is { } problem)
        {
            return (null, problem);
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var note = saved.Notes.Find(n => n.Id == id);
            if (note is null)
            {
                return (null, Gone);
            }

            note.Text = text!;
            note.Changed = clock.GetUtcNow().UtcDateTime;
            file.Save(saved);
            return (note, null);
        }
    }

    public void Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Notes.RemoveAll(n => n.Id == id) > 0)
            {
                file.Save(saved);
            }
        }
    }
}

public static class NotesApi
{
    public static void MapNotesApi(this WebApplication app)
    {
        app.MapGet("/api/notes", (string? on, HttpContext context, Notes notes) =>
        {
            if (!Notes.Fits(on))
            {
                return NotSupported();
            }

            var permissions = Notes.PermissionsFor(on!);
            if (!Access.Can(context, permissions.See))
            {
                return Access.NotAllowed();
            }

            if (RefuseComputer(context, on!, DeviceGroups.View) is { } refused)
            {
                return refused;
            }

            var deletesAny = Access.Can(context, permissions.DeleteAny);
            return Results.Ok(notes.On(on!).Select(note => new
            {
                id = note.Id,
                text = note.Text,
                by = note.By,
                at = note.At,
                changed = note.Changed,
                mine = IsTheirs(context, note),
                canDelete = deletesAny || IsTheirs(context, note),
            }));
        });

        app.MapPost("/api/notes", (NoteForm form, HttpContext context, Notes notes, ActivityLog log) =>
        {
            if (!Notes.Fits(form.On))
            {
                return NotSupported();
            }

            var on = form.On!;
            var refused = Access.RefuseUnless(context, Notes.PermissionsFor(on).See) ?? RefuseComputer(context, on, DeviceGroups.Change);
            if (refused is not null)
            {
                return refused;
            }

            var (note, problem) = notes.Add(on, form.Text, ActivityLog.Who(context));
            if (note is null)
            {
                return Results.BadRequest(new { error = problem });
            }

            log.Record(context, Notes.Area(on), "note.add", $"Added a note on {NameOf(form, on)}", target: NameOf(form, on));
            return Results.Ok(new { id = note.Id });
        });

        app.MapPost("/api/notes/{id}", (string id, NoteForm form, HttpContext context, Notes notes, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }

            if (notes.Find(id) is not { } note)
            {
                return NotFound();
            }

            if (!Access.Can(context, Notes.PermissionsFor(note.On).See) || !IsTheirs(context, note))
            {
                return Access.Forbidden("Only the author of a note can edit it.");
            }

            if (RefuseComputer(context, note.On, DeviceGroups.Change) is { } wrongGroup)
            {
                return wrongGroup;
            }

            var (changed, problem) = notes.Change(id, form.Text);
            if (changed is null)
            {
                return Results.BadRequest(new { error = problem });
            }

            log.Record(
                context,
                Notes.Area(note.On),
                "note.change",
                $"Changed a note on {NameOf(form, note.On)}",
                target: NameOf(form, note.On));
            return Results.Ok();
        });

        app.MapPost("/api/notes/{id}/delete", (string id, NoteForm? form, HttpContext context, Notes notes, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }

            if (notes.Find(id) is not { } note)
            {
                return NotFound();
            }

            var permissions = Notes.PermissionsFor(note.On);
            var isTheirs = IsTheirs(context, note);
            if (!Access.Can(context, permissions.See) || !(isTheirs || Access.Can(context, permissions.DeleteAny)))
            {
                return Access.Forbidden("Only the author, or a user with permission to edit the item, can delete a note.");
            }

            if (RefuseComputer(context, note.On, DeviceGroups.Change) is { } wrongGroup)
            {
                return wrongGroup;
            }

            notes.Delete(id);
            var whose = isTheirs ? "their" : $"{note.By}'s";
            log.Record(
                context,
                Notes.Area(note.On),
                "note.delete",
                $"Deleted {whose} note on {NameOf(form, note.On)}",
                target: NameOf(form, note.On));
            return Results.Ok();
        });
    }

    private static IResult NotSupported() => Results.BadRequest(new { error = Notes.NotSupported });

    private static IResult NotFound() => Results.NotFound(new { error = Notes.Gone });

    private static bool IsTheirs(HttpContext context, Note note) =>
        string.Equals(note.By, ActivityLog.Who(context), StringComparison.OrdinalIgnoreCase);

    // notes on a computer follow its group, same as everything else on it
    private static IResult? RefuseComputer(HttpContext context, string on, int level)
    {
        if (!on.StartsWith(Notes.Computer, StringComparison.Ordinal))
        {
            return null;
        }

        var id = on[Notes.Computer.Length..];
        var clients = context.RequestServices.GetRequiredService<Clients>();
        if ((clients.Find(id) ?? clients.FindGone(id)) is not { } client)
        {
            return null;
        }

        if (!DeviceGroups.Sees(context, client))
        {
            return DeviceGroups.Gone();
        }

        return DeviceGroups.CanAt(context, Permissions.SeatsView, client, level)
            ? null
            : Access.Forbidden($"Your roles can read the notes on {client.Computer}. Writing one takes View, run and change in its group.");
    }

    // the page sends the name along, it's only for the log
    private static string NameOf(NoteForm? form, string on)
    {
        var name = form?.Name?.Trim();
        var isUsable = name is { Length: > 0 and <= 120 } && !name.Any(char.IsControl);
        return isUsable ? name! : on;
    }
}
