namespace RabbidLab.Server;

/// <summary>accounts.json</summary>
public sealed class AccountsFile
{
    public List<LocalAccount> Local { get; set; } = [];
    public DirectorySignIn? Directory { get; set; }

    /// <summary>a lost roles.json isn't built again from what's in here once this is on</summary>
    public bool HasRoles { get; set; }
}

/// <summary>one of our own accounts</summary>
public sealed class LocalAccount
{
    public string Username { get; set; } = "";
    public string Hash { get; set; } = "";

    /// <summary>admin or user, only read when roles.json has to be built. Accounts older than roles were administrators</summary>
    public string Role { get; set; } = Roles.Admin;

    /// <summary>changes with the password, and every session with the old one ends</summary>
    public string Stamp { get; set; } = "";

    public DateTime Created { get; set; }
}

/// <summary>the domain people sign in from</summary>
public sealed class DirectorySignIn
{
    public string Domain { get; set; } = "";

    /// <summary>null is Automatic, whichever answers first</summary>
    public string? Server { get; set; }

    /// <summary>older than roles: who could sign in, empty was everybody. Only read to build roles.json</summary>
    public string Group { get; set; } = "";

    /// <summary>older than roles: who was an administrator, empty was everybody</summary>
    public string AdminGroup { get; set; } = "";

    public string Stamp { get; set; } = "";
}
