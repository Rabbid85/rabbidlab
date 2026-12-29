namespace RabbidLab.Server;

public enum LdapChange
{
    Add,
    Replace,
    Delete,
}

/// <summary>a change to one attribute, Delete without values clears it</summary>
public sealed record LdapMod(LdapChange Change, string Attribute, params object[] Values);

/// <summary>AD said no, with its result code and its own words</summary>
public sealed class LdapRefused(int code, string message) : Exception(message)
{
    public const int NoSuchAttribute = 16;
    public const int ConstraintViolation = 19;
    public const int AttributeExists = 20;
    public const int NoSuchObject = 32;
    public const int InsufficientRights = 50;
    public const int Unwilling = 53;
    public const int EntryExists = 68;

    public int Code { get; } = code;
}
