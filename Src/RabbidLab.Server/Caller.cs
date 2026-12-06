namespace RabbidLab.Server;

/// <summary>Who an AD request is for and the permission it used. Keeps the directory tools inside the person's roles: their OUs (Roles.Reach) and nobody at or above their tier (Roles.Outranking). None = Rabbid Lab itself.</summary>
public sealed record Caller(Who Who, string Permission, Roles Roles)
{
    private static readonly AsyncLocal<Caller?> Now = new();

    public static Caller? Current => Now.Value;

    /// <summary>Set for the rest of this request: it flows into everything the request awaits, and is gone when it ends.</summary>
    public static void Set(Caller? caller) => Now.Value = caller;

    /// <summary>The OUs this request may touch, or null for everywhere the service account reaches.</summary>
    public IReadOnlyList<string>? Reach() => Roles.Reach(Who, Permission);

    public IReadOnlyList<Role> Outranking() => Roles.Outranking(Who);
}
