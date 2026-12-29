namespace RabbidLab.Server;

/// <summary>an account option people can switch, On and Off are the lines in the activity log</summary>
public sealed record AccountOption(
    string Id,
    string Name,
    int Bit,
    string On,
    string Off)
{
    public string Describe(string username, bool isOn) => (isOn ? On : Off).Replace("{0}", username);
}

public static class AccountOptions
{
    public const string MustChange = "mustchange";
    public const string CannotChange = "cannotchange";

    // a bit of 0 means it isn't in userAccountControl and needs code of its own
    private static readonly AccountOption[] All =
    [
        new(
            MustChange,
            "Must change password at next sign-in",
            0,
            "Required {0} to change password at next sign-in",
            "Cleared the requirement for {0} to change password at next sign-in"),
        new(
            CannotChange,
            "Cannot change password",
            0,
            "Prevented {0} from changing their password",
            "Allowed {0} to change their password"),
        new(
            "noexpiry",
            "Password never expires",
            AccountFlags.DontExpire,
            "Set {0}'s password to never expire",
            "Set {0}'s password to expire per policy"),
        new(
            "sensitive",
            "Account is sensitive and cannot be delegated",
            AccountFlags.NotDelegated,
            "Marked {0} as sensitive and cannot be delegated",
            "Allowed delegation for {0}"),
        new(
            "smartcard",
            "Smart card required",
            AccountFlags.SmartcardRequired,
            "Required a smart card for {0}",
            "Removed the smart card requirement for {0}"),
        new(
            "reversible",
            "Reversible encryption",
            AccountFlags.ReversiblePassword,
            "Enabled reversible password encryption for {0}",
            "Disabled reversible password encryption for {0}"),
        new(
            "des",
            "DES encryption only",
            AccountFlags.DesKeysOnly,
            "Set {0} to use only Kerberos DES encryption types",
            "Cleared the Kerberos DES-only setting for {0}"),
        new(
            "preauth",
            "No Kerberos preauthentication",
            AccountFlags.NoPreauthNeeded,
            "Disabled Kerberos preauthentication for {0}",
            "Enabled Kerberos preauthentication for {0}"),
        new(
            "notreq",
            "Password not required",
            AccountFlags.PasswordNotRequired,
            "Set {0} to not require a password",
            "Required a password for {0}"),
    ];

    /// <summary>throws when a page sends something we don't know</summary>
    public static AccountOption Get(string? id) =>
        All.FirstOrDefault(option => option.Id.Equals(id?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ToolProblem("That is not a valid account option.");
}

/// <summary>the bits of userAccountControl</summary>
public static class AccountFlags
{
    public const int Disabled = 0x2;
    public const int LockedOut = 0x10;
    public const int PasswordNotRequired = 0x20;
    public const int ReversiblePassword = 0x80;
    public const int NormalAccount = 0x200;
    public const int Workstation = 0x1000;
    public const int DomainController = 0x2000;
    public const int DontExpire = 0x10000;
    public const int SmartcardRequired = 0x40000;
    public const int TrustedForDelegation = 0x80000;
    public const int NotDelegated = 0x100000;
    public const int DesKeysOnly = 0x200000;
    public const int NoPreauthNeeded = 0x400000;
    public const int TrustedToAuthenticate = 0x1000000;
}
