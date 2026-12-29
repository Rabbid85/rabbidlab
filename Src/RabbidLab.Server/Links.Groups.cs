namespace RabbidLab.Server;

public sealed partial class Links
{
    private static List<string> Known(LinksFile saved) => Grouping.Known(saved.Groups, saved.Links.Select(link => link.Group));

    public IReadOnlyList<string> Groups()
    {
        lock (file.Gate)
        {
            RemoveExpired();
            return Known(file.Read());
        }
    }

    /// <summary>an empty one, gives back what's wrong or null</summary>
    public string? AddGroup(string? name)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var groups = Known(saved);
            if (Grouping.Add(groups, name) is { } problem)
            {
                return problem;
            }

            saved.Groups = groups;
            Store(saved);
            return null;
        }
    }

    /// <summary>its links go with it</summary>
    public string? RenameGroup(string? name, string? to)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var groups = Known(saved);
            if (Grouping.Rename(groups, name, to, out var old) is { } problem)
            {
                return problem;
            }

            Regroup(saved, old, PlainText.Trimmed(to));
            saved.Groups = groups;
            Store(saved);
            return null;
        }
    }

    /// <summary>gives back how many links are without a group now, null when there was no such group</summary>
    public int? DeleteGroup(string? name)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var groups = Known(saved);
            if (!Grouping.Remove(groups, name, out var old))
            {
                return null;
            }

            var moved = Regroup(saved, old, null);
            saved.Groups = groups;
            Store(saved);
            return moved;
        }
    }

    public void OrderGroups(IReadOnlyList<string>? names)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Groups = Grouping.Order(Known(saved), names);
            Store(saved);
        }
    }

    private static int Regroup(LinksFile saved, string from, string? to)
    {
        var moved = 0;
        for (var i = 0; i < saved.Links.Count; i++)
        {
            if (Grouping.Same.Equals(saved.Links[i].Group, from))
            {
                Change(saved, i, link => link.Group = to);
                moved++;
            }
        }
        return moved;
    }

    /// <summary>puts the links in this group, in this order</summary>
    public string? Arrange(string? group, IReadOnlyList<string>? ids)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var groups = Known(saved);
            var (name, problem) = Grouping.Join(groups, group);
            if (problem is not null)
            {
                return problem;
            }
            saved.Groups = groups;

            var indexes = (ids ?? []).Select(id => IndexOf(saved, id)).Where(index => index >= 0).ToList();
            for (var place = 0; place < indexes.Count; place++)
            {
                Change(saved, indexes[place], link =>
                {
                    link.Group = name;
                    link.Place = place;
                });
            }
            Store(saved);
            return null;
        }
    }
}
