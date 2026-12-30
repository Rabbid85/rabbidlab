using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>one thing somebody got through us. Key is a group's DN, the Took ones are set once it was taken back</summary>
public sealed class GivenEntry
{
    public string Id { get; set; } = "";
    public string System { get; set; } = "ad";

    /// <summary>account or group</summary>
    public string Kind { get; set; } = "";
    public string Key { get; set; } = "";
    public string What { get; set; } = "";
    public DateTime At { get; set; }
    public string By { get; set; } = "";

    /// <summary>the title of the change that did it</summary>
    public string How { get; set; } = "";
    public DateTime? TookAt { get; set; }
    public string? TookBy { get; set; }
    public string? TookHow { get; set; }
}

/// <summary>no GUID as long as we only saw them in a group's member list</summary>
public sealed class GivenPerson
{
    public string? Guid { get; set; }
    public string Dn { get; set; } = "";
    public string Name { get; set; } = "";
    public List<GivenEntry> Entries { get; set; } = [];
}

/// <summary>given.json</summary>
public sealed class GivenFile
{
    public List<GivenPerson> People { get; set; } = [];
}

/// <summary>what each person got through us, from the change journal. Offboarding takes back exactly that</summary>
public sealed class GivenStore
{
    /// <summary>for one person, past that the oldest one that was taken back goes</summary>
    public const int Most = 500;

    private const string Account = "account";
    private const string Group = "group";

    private readonly JsonFile<GivenFile> file;

    public GivenStore(DataFolder folder, ChangeJournal journal)
    {
        file = folder.Json<GivenFile>("given.json", JsonStyle.Indented);
        journal.Added += Note;
    }

    /// <summary>newest first, with what was taken back since</summary>
    public IReadOnlyList<GivenEntry> For(string dn)
    {
        lock (file.Gate)
        {
            return file.Read().People
                .Where(person => IsSame(person.Dn, dn))
                .SelectMany(person => person.Entries)
                .OrderByDescending(entry => entry.At)
                .ToList();
        }
    }

    public void Note(Change change)
    {
        if (change.Object.Kind is not ("user" or "group") || change.Steps.Count == 0)
        {
            return;
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var isUser = change.Object.Kind == "user";
            var isChanged = isUser && FollowRename(saved, change.Object);
            foreach (var step in change.Steps)
            {
                isChanged |= isUser ? NoteUser(saved, change, step) : NoteMembers(saved, change, step);
            }

            if (isChanged)
            {
                file.Save(saved);
            }
        }
    }

    // a move or a rename keeps the GUID and changes the DN
    private static bool FollowRename(GivenFile saved, ChangedObject user)
    {
        if (Find(saved, user.Guid, user.Dn) is not { } person || (IsSame(person.Dn, user.Dn) && person.Name == user.Name))
        {
            return false;
        }

        person.Dn = user.Dn;
        person.Name = user.Name;
        return true;
    }

    private static bool NoteUser(GivenFile saved, Change change, ChangeStep step)
    {
        var user = change.Object;
        if (step.Label == "Account" && step.Before is ["None"])
        {
            var person = FindOrAdd(saved, user.Guid, user.Dn, user.Name);
            return Give(person, Account, "", $"Account {step.After.FirstOrDefault() ?? user.Name}", change);
        }

        if (step.Label == "Location" && step.After is ["Recycle Bin"] or ["Deleted permanently"])
        {
            return Find(saved, user.Guid, user.Dn) is { } deleted && TakeAll(deleted.Entries, change);
        }

        if (step.Undo is not { Kind: "groups" } undo)
        {
            return false;
        }

        // the undo is the other way around: what it removes is what they just got
        var isChanged = false;
        foreach (var group in undo.Remove ?? [])
        {
            var person = FindOrAdd(saved, user.Guid, user.Dn, user.Name);
            isChanged |= Give(person, Group, group, $"Group {Ldap.Name(group)}", change);
        }

        if (Find(saved, user.Guid, user.Dn) is { } known)
        {
            isChanged |= TakeGroups(known, undo.Add ?? [], change);
        }

        return isChanged;
    }

    private static bool NoteMembers(GivenFile saved, Change change, ChangeStep step)
    {
        if (step.Undo is not { Kind: "members" } undo)
        {
            return false;
        }

        var group = change.Object;
        var isChanged = false;
        foreach (var member in undo.Remove ?? [])
        {
            var person = FindOrAdd(saved, null, member, Ldap.Name(member));
            isChanged |= Give(person, Group, group.Dn, $"Group {group.Name}", change);
        }

        foreach (var member in undo.Add ?? [])
        {
            isChanged |= Find(saved, null, member) is { } person && TakeGroups(person, [group.Dn], change);
        }

        return isChanged;
    }

    private static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // someone we only knew by DN can turn out to be someone we have by GUID
    private static GivenPerson? Find(GivenFile saved, string? guid, string dn)
    {
        var byGuid = guid is null ? null : saved.People.Find(person => person.Guid is { } own && IsSame(own, guid));
        var byDn = saved.People.Find(person =>
            person != byGuid && IsSame(person.Dn, dn) && (person.Guid is null || guid is null));
        if (byGuid is null)
        {
            if (byDn is not null && guid is not null)
            {
                byDn.Guid = guid;
            }

            return byDn;
        }

        if (byDn is { Guid: null })
        {
            byGuid.Entries.AddRange(byDn.Entries);
            saved.People.Remove(byDn);
        }

        return byGuid;
    }

    private static GivenPerson FindOrAdd(GivenFile saved, string? guid, string dn, string name)
    {
        if (Find(saved, guid, dn) is { } known)
        {
            return known;
        }

        var person = new GivenPerson { Guid = guid, Dn = dn, Name = name };
        saved.People.Add(person);
        return person;
    }

    private static bool Give(GivenPerson person, string kind, string key, string what, Change change)
    {
        if (person.Entries.Exists(entry => entry.TookAt is null && entry.Kind == kind && IsSame(entry.Key, key)))
        {
            return false;
        }

        person.Entries.Add(new GivenEntry
        {
            Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(5)),
            Kind = kind,
            Key = key,
            What = what,
            At = change.At,
            By = change.By,
            How = change.Title,
        });

        if (person.Entries.Count > Most && person.Entries.Where(entry => entry.TookAt is not null).MinBy(entry => entry.TookAt) is { } oldest)
        {
            person.Entries.Remove(oldest);
        }

        return true;
    }

    private static bool TakeGroups(GivenPerson person, List<string> groups, Change change)
    {
        var theirs = groups
            .Select(group => person.Entries.Find(entry => entry.TookAt is null && entry.Kind == Group && IsSame(entry.Key, group)))
            .OfType<GivenEntry>()
            .ToList();
        return TakeAll(theirs, change);
    }

    private static bool TakeAll(List<GivenEntry> entries, Change change)
    {
        var open = entries.Where(entry => entry.TookAt is null).ToList();
        foreach (var entry in open)
        {
            entry.TookAt = change.At;
            entry.TookBy = change.By;
            entry.TookHow = change.Title;
        }

        return open.Count > 0;
    }
}

public static class GivenApi
{
    public static void MapGivenApi(this WebApplication app)
    {
        // it listens to the journal, so it has to be there before somebody opens a panel
        app.Services.GetRequiredService<GivenStore>();

        app.MapGet("/api/ad/users/{username}/given", Read);
    }

    // reads the person from AD first, that keeps it to the part the caller may see
    private static Task<IResult> Read(string username, HttpContext context, IDirectoryTools tools, GivenStore given) =>
        UsersApi.Try(
            context,
            Permissions.AdView,
            async () =>
            {
                var user = await tools.User(username, context.RequestAborted);
                return Results.Ok(new { entries = given.For(user.Dn) });
            },
            change: false);
}
