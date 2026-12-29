using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the links in links.json</summary>
public sealed partial class Links(DataFolder folder, TimeProvider clock)
{
    private const int Most = 500;
    private const int MostOwn = 100;
    private const int MostDescription = 200;
    private const string Gone = "Link not found. It may have been deleted.";

    private readonly JsonFile<LinksFile> file = folder.Json<LinksFile>("links.json", JsonStyle.Indented);
    private int revision;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>goes up with every change, so open pages know to read the links again</summary>
    public int Revision
    {
        get
        {
            lock (file.Gate)
            {
                return revision;
            }
        }
    }

    public IReadOnlyList<Link> All()
    {
        lock (file.Gate)
        {
            RemoveExpired();
            return [.. file.Read().Links];
        }
    }

    private void Store(LinksFile saved)
    {
        file.Save(saved);
        revision++;
    }

    private void RemoveExpired()
    {
        var saved = file.Read();
        if (saved.Links.RemoveAll(link => link.Expires <= Now) > 0)
        {
            Store(saved);
        }
    }

    private static int IndexOf(LinksFile saved, string id) => saved.Links.FindIndex(link => link.Id == id);

    private static Link Change(LinksFile saved, int index, Action<Link> change)
    {
        var link = saved.Links[index].Copy();
        change(link);
        saved.Links[index] = link;
        return link;
    }

    private static bool IsWeb(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    // --- who sees what ---
    /// <summary>an owner's link stays theirs, managing links doesn't change that</summary>
    public static bool Sees(Link link, string person, IReadOnlySet<string> roles, bool manages)
    {
        if (link.Owner is not null)
        {
            return link.Owner == person;
        }
        return manages || link.Roles is not { Count: > 0 } || link.Roles.Any(roles.Contains);
    }

    public IReadOnlyList<string> HiddenOf(string person)
    {
        lock (file.Gate)
        {
            return [.. file.Read().Hidden.GetValueOrDefault(person) ?? []];
        }
    }

    /// <summary>only on this person's own page. False when the link is gone</summary>
    public bool Hide(string person, string id, bool hidden)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (IndexOf(saved, id) < 0)
            {
                return false;
            }

            var ids = HiddenOf(person).Where(other => other != id).ToList();
            if (hidden)
            {
                ids.Add(id);
            }

            saved.Hidden = new(saved.Hidden) { [person] = ids };
            if (ids.Count == 0)
            {
                saved.Hidden.Remove(person);
            }
            Store(saved);
            return true;
        }
    }

    // --- changes ---
    /// <summary>no id makes a new one</summary>
    public (Link? Link, string? Problem) Save(string? id, LinkForm form, LinkSaver saver)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var (link, problem) = Put(saved, id, form, saver);
            if (link is not null)
            {
                Store(saved);
            }
            return (link, problem);
        }
    }

    private (Link? Link, string? Problem) Put(LinksFile saved, string? id, LinkForm form, LinkSaver saver)
    {
        if (Problem(form) is { } problem)
        {
            return (null, problem);
        }

        var index = id is null ? -1 : IndexOf(saved, id);
        if (id is not null && index < 0)
        {
            return (null, Gone);
        }

        var old = index < 0 ? null : saved.Links[index];
        if (old is null && saved.Links.Count >= Most)
        {
            return (null, $"{Product.Title} supports up to {Most} links.");
        }

        var isNewToOwner = saver.Owner is not null && old?.Owner != saver.Owner;
        if (isNewToOwner && saved.Links.Count(link => link.Owner == saver.Owner) >= MostOwn)
        {
            return (null, $"You can have up to {MostOwn} links only you see.");
        }

        var groups = Known(saved);
        var (group, groupProblem) = Grouping.Join(groups, form.Group);
        if (groupProblem is not null)
        {
            return (null, groupProblem);
        }
        saved.Groups = groups;

        var made = Made(form, old, group, saver);
        if (old is null)
        {
            saved.Links.Add(made);
        }
        else
        {
            saved.Links[index] = made;
        }
        return (made, null);
    }

    private static string? Problem(LinkForm form)
    {
        if (form.Who == "roles" && RolesOf(form) is null)
        {
            return "Select at least one role that sees the link.";
        }
        if (form.Catalog?.Length > 120)
        {
            return "That is not a portal in the catalogue.";
        }
        if (Clean(form.Url) is not { } url)
        {
            return "Enter a valid URL. Links start with http://, https:// or another scheme, such as ssh://.";
        }

        var isTooLong = NameOf(form, url).Length > 60
            || form.Description?.Length > MostDescription
            || form.Group?.Length > 40
            || form.Address?.Length > 100;
        if (isTooLong)
        {
            return "Too long. Names can be up to 60 characters, groups 40 and descriptions 200.";
        }
        return IsIcon(form.Icon) ? null : "The icon must be an image of 192 KB or less.";
    }

    private static bool IsIcon(string? icon)
    {
        if (string.IsNullOrEmpty(icon) || icon == Link.NoIcon)
        {
            return true;
        }

        // base64 is a third bigger, plus a bit for the data:image/... in front
        return icon.StartsWith("data:image/", StringComparison.Ordinal) && icon.Length <= SiteIcons.MaxSize * 4 / 3 + 64;
    }

    private static string NameOf(LinkForm form, string url) => PlainText.Trimmed(form.Name) ?? new Uri(url).Host;

    private static List<string>? RolesOf(LinkForm form)
    {
        if (form.Who != "roles")
        {
            return null;
        }
        List<string> roles = [.. (form.Roles ?? []).Select(PlainText.Trimmed).OfType<string>().Distinct()];
        return roles.Count == 0 ? null : roles;
    }

    private Link Made(LinkForm form, Link? old, string? group, LinkSaver saver)
    {
        var url = Clean(form.Url)!;
        var isShared = saver.Owner is null;
        var link = new Link
        {
            Id = old?.Id ?? Ids.New(),
            Added = old?.Added ?? Now,
            AddedBy = old is null ? saver.Name : old.AddedBy,
            Name = NameOf(form, url),
            Url = url,
            Description = PlainText.Trimmed(form.Description),
            Address = PlainText.Trimmed(form.Address),
            Group = group,
            Icon = PlainText.Trimmed(form.Icon),
            IconFrom = IconFrom(form, old),
            Place = form.Place ?? old?.Place,
            Sensor = isShared ? old?.Sensor : null,
            Roles = isShared ? RolesOf(form) : null,
            Owner = saver.Owner,
            Catalog = PlainText.Trimmed(form.Catalog) ?? (old?.Url == url ? old.Catalog : null),
        };

        if (saver.Testing && DevTools.IsTest(url))
        {
            link.Test = DevTools.IsDown(url) ? "down" : "up";
            link.Expires = Now + DevTools.Lasts;
        }
        return link;
    }

    private static string? IconFrom(LinkForm form, Link? old)
    {
        var icon = PlainText.Trimmed(form.Icon);
        if (icon is null)
        {
            return null;
        }
        return icon == old?.Icon ? old.IconFrom : PlainText.Trimmed(form.IconFrom) ?? Link.Uploaded;
    }

    /// <summary>null takes the sensor off</summary>
    public Link? SetSensor(string id, string? sensor)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var index = IndexOf(saved, id);
            if (index < 0)
            {
                return null;
            }

            var link = Change(saved, index, changed => changed.Sensor = sensor);
            Store(saved);
            return link;
        }
    }

    public Link? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var index = IndexOf(saved, id);
            if (index < 0)
            {
                return null;
            }

            var link = saved.Links[index];
            saved.Links.RemoveAt(index);
            saved.Hidden = saved.Hidden
                .ToDictionary(person => person.Key, person => person.Value.Where(hidden => hidden != id).ToList())
                .Where(person => person.Value.Count > 0)
                .ToDictionary();
            Store(saved);
            checks.Remove(id);
            return link;
        }
    }

    /// <summary>adds http:// when there's no scheme, null when it can't be an address</summary>
    public static string? Clean(string? address)
    {
        var text = address?.Trim() ?? "";
        if (text.Length is 0 or > 2000)
        {
            return null;
        }

        if (!Scheme().IsMatch(text))
        {
            text = "http://" + text;
        }

        var isAddress = Uri.TryCreate(text, UriKind.Absolute, out var url)
            && url.Host.Length > 0
            && url.Scheme is not ("javascript" or "data" or "file" or "vbscript");
        return isAddress ? url!.ToString() : null;
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9+.-]*://")]
    private static partial Regex Scheme();
}
