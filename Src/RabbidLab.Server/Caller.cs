namespace RabbidLab.Server;

/// <summary>who an AD request is for, so the directory tools stay inside that person's roles. None means it's Rabbid Lab itself</summary>
public sealed record Caller(Who Who, string Permission, Roles Roles)
{
    private static readonly AsyncLocal<Caller?> Now = new();

    public static Caller? Current => Now.Value;

    /// <summary>for the rest of this request and everything it awaits</summary>
    public static void Set(Caller? caller) => Now.Value = caller;

    /// <summary>the OUs it may touch, null for everywhere the service account reaches</summary>
    public IReadOnlyList<string>? Reach() => Roles.Reach(Who, Permission);

    public IReadOnlyList<Role> Outranking() => Roles.Outranking(Who);
}
