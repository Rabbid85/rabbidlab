namespace RabbidLab.Server;

/// <summary>something we keep for one account. The source counts too, a local bob isn't the domain's bob</summary>
public interface IAccountEntry
{
    string Source { get; }

    string Username { get; }
}

public static class AccountEntry
{
    public static bool Is(this IAccountEntry entry, string source, string username) =>
        entry.Source == source && string.Equals(entry.Username, username, StringComparison.OrdinalIgnoreCase);

    public static bool Is(this IAccountEntry entry, Who who) => entry.Is(who.Source, who.Username);
}
