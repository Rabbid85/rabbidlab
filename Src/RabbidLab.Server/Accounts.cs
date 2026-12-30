using System.Security.Cryptography;

namespace RabbidLab.Server;

/// <summary>our own accounts and the domain people sign in from. With neither of them we aren't set up yet</summary>
public sealed class Accounts(DataFolder folder)
{
    private const int LeastPassword = 8;
    private const int LongestUsername = 64;

    /// <summary>said to whoever tries to set us up twice</summary>
    public static readonly string AlreadySetUp = $"{Product.Title} is already set up. Sign in instead.";

    // the ones everybody tries first
    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "password1", "password12", "password123", "passw0rd", "p@ssword", "p@ssw0rd",
        "12345678", "123456789", "1234567890", "87654321", "11111111", "00000000", "88888888",
        "qwertyui", "qwertyuiop", "qwerty123", "1q2w3e4r", "1qaz2wsx", "qazwsxedc", "zaq12wsx", "abc12345", "abcd1234",
        "iloveyou", "sunshine", "princess", "football", "baseball", "superman", "trustno1",
        "welcome1", "welcome123", "letmein1", "letmein123", "changeme", "changeme1", "changeme123",
        "admin123", "admin1234", "administrator", "rabbidlab", "rabbid lab",
    };

    // --add-admin writes it while the server runs
    private readonly JsonFile<AccountsFile> file = folder.Json<AccountsFile>("accounts.json", JsonStyle.Indented, watch: true);

    /// <summary>a file nobody can read counts as set up, or the next visitor could do it again</summary>
    public bool SetUp
    {
        get
        {
            lock (file.Gate)
            {
                return IsSetUp(file.Read()) || file.Broken;
            }
        }
    }

    public DirectorySignIn? Directory => file.Read().Directory;

    public bool HasRoles => file.Read().HasRoles;

    /// <summary>null when both are fine</summary>
    public static string? Problem(string? username, string? password)
    {
        if (PlainText.Trimmed(username) is not { } name)
        {
            return "Enter a username.";
        }

        return name.Length > LongestUsername || !name.All(IsUsernameLetter)
            ? "The username can contain only letters, numbers, periods, hyphens and underscores."
            : Weak(name, password);
    }

    /// <summary>null when it's good enough</summary>
    public static string? Weak(string username, string? password)
    {
        if (password is null || password.Length < LeastPassword)
        {
            return "The password must be at least 8 characters.";
        }

        var isEasy = IsSame(password, username) || CommonPasswords.Contains(password) || password.Distinct().Count() == 1;
        return isEasy ? "This password is too easy to guess. Enter a different password." : null;
    }

    public void NoteRoles()
    {
        lock (file.Gate)
        {
            // saving over a file we couldn't read would open the setup again
            var all = file.Read();
            if (all.HasRoles || file.Broken)
            {
                return;
            }

            all.HasRoles = true;
            file.Save(all);
        }
    }

    public LocalAccount? Find(string? username) => username is null ? null : Find(file.Read(), username.Trim());

    /// <summary>the first account, Problem says why there isn't one</summary>
    public (LocalAccount? Account, string? Problem) SetUpLocal(string? username, string? password)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            if ((SetUpProblem(all) ?? Problem(username, password)) is { } problem)
            {
                return (null, problem);
            }

            var account = NewAccount(username!.Trim(), password!, Roles.Admin);
            all.Local.Add(account);
            all.HasRoles = true;
            file.Save(all);
            return (account, null);
        }
    }

    /// <summary>null when it worked</summary>
    public string? SetUpDirectory(string domain, string? server)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            if (SetUpProblem(all) is { } problem)
            {
                return problem;
            }

            all.Directory = new DirectorySignIn { Domain = domain, Server = server, Stamp = NewStamp() };
            all.HasRoles = true;
            file.Save(all);
            return null;
        }
    }

    public void AddAdmin(string username, string password) => Add(username, password, Roles.Admin);

    /// <summary>replaces the one with that name, and its sessions end</summary>
    public void Add(string username, string password, string role)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            all.Local.RemoveAll(account => IsSame(account.Username, username));
            all.Local.Add(NewAccount(username, password, role));
            file.Save(all);
        }
    }

    public IReadOnlyList<(string Username, string Role, DateTime Created)> List()
    {
        lock (file.Gate)
        {
            return file.Read().Local
                .OrderBy(account => account.Username, StringComparer.OrdinalIgnoreCase)
                .Select(account => (account.Username, account.Role, account.Created))
                .ToList();
        }
    }

    /// <summary>a new account with only the User role, null when it worked</summary>
    public string? Create(string? username, string? password)
    {
        if (Problem(username, password) is { } problem)
        {
            return problem;
        }

        var name = username!.Trim();
        lock (file.Gate)
        {
            var all = file.Read();
            if (Find(all, name) is not null)
            {
                return $"An account named {name} already exists.";
            }

            all.Local.Add(NewAccount(name, password!, Roles.User));
            file.Save(all);
            return null;
        }
    }

    /// <summary>their sessions end. Null when it worked</summary>
    public string? SetPassword(string username, string? password)
    {
        if (Weak(username, password) is { } problem)
        {
            return problem;
        }

        lock (file.Gate)
        {
            var all = file.Read();
            if (Find(all, username) is not { } account)
            {
                return Missing(username);
            }

            account.Hash = PasswordHash.Make(password!);
            account.Stamp = NewStamp();
            file.Save(all);
            return null;
        }
    }

    /// <summary>whether they may go is up to Roles.Forget. Null when it worked</summary>
    public string? Remove(string username)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            if (Find(all, username) is not { } account)
            {
                return Missing(username);
            }

            all.Local.Remove(account);
            file.Save(all);
            return null;
        }
    }

    /// <summary>null for a wrong password, and for a name that doesn't exist it takes just as long</summary>
    public LocalAccount? Check(string? username, string? password)
    {
        var account = Find(username);
        if (!PasswordHash.Matches(password ?? "", account?.Hash ?? PasswordHash.Nobody) || account is null)
        {
            return null;
        }

        Strengthen(account.Username, password!);
        return account;
    }

    // we only have the password right after they typed it, so an old hash gets redone now
    private void Strengthen(string username, string password)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            if (file.Broken || Find(all, username) is not { } account || !PasswordHash.IsWeak(account.Hash))
            {
                return;
            }

            account.Hash = PasswordHash.Make(password);
            file.Save(all);
        }
    }

    private static bool IsSetUp(AccountsFile all) => all.Local.Count > 0 || all.Directory is not null;

    private string? SetUpProblem(AccountsFile all)
    {
        if (IsSetUp(all))
        {
            return AlreadySetUp;
        }

        const string fix = "Restore the file from a backup, or add an administrator with --add-admin.";
        return file.Broken ? $"accounts.json cannot be read, so {Product.Title} cannot be set up again here. {fix}" : null;
    }

    private static bool IsUsernameLetter(char letter) => char.IsAsciiLetterOrDigit(letter) || letter is '.' or '-' or '_';

    private static LocalAccount? Find(AccountsFile all, string username) =>
        all.Local.FirstOrDefault(account => IsSame(account.Username, username));

    private static bool IsSame(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static string Missing(string username) => $"The account {username} does not exist.";

    private static LocalAccount NewAccount(string username, string password, string role) =>
        new()
        {
            Username = username,
            Hash = PasswordHash.Make(password),
            Role = role,
            Stamp = NewStamp(),
            Created = DateTime.UtcNow,
        };

    private static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}
