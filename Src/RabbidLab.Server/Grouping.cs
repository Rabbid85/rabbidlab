namespace RabbidLab.Server;

/// <summary>the groups on Links and Sensors, in the order someone put them. Capitals don't matter</summary>
public static class Grouping
{
    public static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;

    private const int Most = 100;
    private const int MostName = 40;
    private const string BadName = "Enter a group name of up to 40 characters.";

    /// <summary>older files have groups in use that aren't on the list, those go last</summary>
    public static List<string> Known(IEnumerable<string> saved, IEnumerable<string?> used)
    {
        var groups = saved.ToList();
        var missing = used.OfType<string>().Distinct(Same).Except(groups, Same).Order(Same);
        groups.AddRange(missing);
        return groups;
    }

    private static int IndexOf(List<string> groups, string? name) =>
        groups.FindIndex(group => Same.Equals(group, PlainText.Trimmed(name)));

    /// <summary>gives back what's wrong, or null</summary>
    public static string? Add(List<string> groups, string? name)
    {
        if (PlainText.Trimmed(name) is not { Length: <= MostName } group)
        {
            return BadName;
        }
        if (groups.Contains(group, Same))
        {
            return $"A group named {group} already exists.";
        }
        if (groups.Count >= Most)
        {
            return $"The limit of {Most} groups has been reached.";
        }
        groups.Add(group);
        return null;
    }

    /// <summary>old is how it was spelled, to find what's in it</summary>
    public static string? Rename(List<string> groups, string? name, string? to, out string old)
    {
        old = "";
        if (PlainText.Trimmed(to) is not { Length: <= MostName } renamed)
        {
            return BadName;
        }

        var index = IndexOf(groups, name);
        if (index < 0)
        {
            return "The group no longer exists.";
        }

        // the same name with other capitals is fine
        var other = IndexOf(groups, renamed);
        if (other >= 0 && other != index)
        {
            return $"A group named {renamed} already exists.";
        }

        old = groups[index];
        groups[index] = renamed;
        return null;
    }

    /// <summary>false when there's no such group</summary>
    public static bool Remove(List<string> groups, string? name, out string old)
    {
        var index = IndexOf(groups, name);
        if (index < 0)
        {
            old = "";
            return false;
        }

        old = groups[index];
        groups.RemoveAt(index);
        return true;
    }

    /// <summary>the ones that aren't in names go last</summary>
    public static List<string> Order(List<string> groups, IReadOnlyList<string>? names)
    {
        var indexes = (names ?? []).Select(name => IndexOf(groups, name)).Where(index => index >= 0);
        return [.. indexes.Select(index => groups[index]).Union(groups, Same)];
    }

    /// <summary>the group in its own spelling, a new one goes last</summary>
    public static (string? Group, string? Problem) Join(List<string> groups, string? name)
    {
        if (PlainText.Trimmed(name) is not { } group)
        {
            return (null, null);
        }

        var index = IndexOf(groups, group);
        if (index >= 0)
        {
            return (groups[index], null);
        }
        return Add(groups, group) is { } problem ? (null, problem) : (group, null);
    }
}

/// <summary>Name to add or delete, Name and To to rename, Names for a new order</summary>
public sealed record GroupForm(string? Name, string? To, List<string>? Names);
