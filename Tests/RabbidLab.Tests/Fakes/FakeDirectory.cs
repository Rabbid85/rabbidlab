using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>a domain with two people to sign in with, acole who is an administrator and jreyes who is not</summary>
public sealed class FakeDirectory : IDirectory
{
    private readonly Dictionary<string, (string Display, string Password)> people = new()
    {
        ["acole"] = ("Avery Cole", "domain pass"),
        ["jreyes"] = ("Jordan Reyes", "user pass"),
    };

    public string? Problem { get; set; }

    public bool Unreachable { get; set; }

    public bool ListsAnonymously { get; set; }

    public int? Threshold { get; set; }

    public string? LastHost { get; private set; }

    public string? LastDomain { get; private set; }

    public int SignIns { get; private set; }

    public HashSet<string> Disabled { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, long> PasswordSet { get; } = new(StringComparer.OrdinalIgnoreCase) { ["acole"] = 100, ["jreyes"] = 100 };

    /// <summary>a sign-in name that is not the account name, and whose it is</summary>
    public Dictionary<string, string> Upns { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string[]> Groups { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["acole"] = ["Domain Admins", "Domain Users"],
        ["jreyes"] = ["Domain Users"],
    };

    public Dictionary<string, string> Sids { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["acole"] = "S-1-5-21-100-200-300-1105",
        ["jreyes"] = "S-1-5-21-100-200-300-1106",
    };

    public Dictionary<string, string> Emails { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["acole"] = "avery@contoso.com",
        ["jreyes"] = "jordan@contoso.com",
    };

    public Task<IReadOnlyList<DomainName>> Domains(string domain, CancellationToken stop) =>
        Task.FromResult<IReadOnlyList<DomainName>>([new(domain, domain.Split('.')[0].ToUpperInvariant()), new("lab.contoso.com", "LAB")]);

    public Task<int?> LockoutThreshold(string domain, CancellationToken stop) => Task.FromResult(Threshold);

    public Task<DirectoryList?> Search(string domain, string host, string? search, CancellationToken stop)
    {
        LastHost = host;
        FailIfAsked();
        if (!ListsAnonymously)
        {
            return Task.FromResult<DirectoryList?>(null);
        }

        List<DirectoryEntry> entries =
        [
            new("group", "Domain Admins", null, "Designated administrators of the domain"),
            new("group", "Domain Users", null, null),
            new("group", "Lab Admins", null, "Runs the lab"),
            new("user", "acole", "Avery Cole", null),
            new("user", "jreyes", "Jordan Reyes", null),
        ];
        var found = string.IsNullOrEmpty(search)
            ? entries.Where(entry => entry.Kind == "group")
            : entries.Where(entry => $"{entry.Name}\n{entry.Display}".Contains(search, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult<DirectoryList?>(new DirectoryList([.. found], false));
    }

    public Task<DirectoryUser?> SignIn(
        string domain,
        string host,
        IReadOnlyCollection<string> groups,
        string username,
        string password,
        CancellationToken stop)
    {
        SignIns++;
        LastHost = host;
        LastDomain = domain;
        FailIfAsked();

        var name = username.Trim().Split('\\')[^1].Split('@')[0];
        name = Upns.GetValueOrDefault(name, name);
        var isRight = people.TryGetValue(name, out var person) && person.Password == password;
        return Task.FromResult(isRight && !Disabled.Contains(name) ? UserOf(name, groups) : null);
    }

    public Task<DirectoryUser?> Match(
        string domain,
        string host,
        string by,
        string value,
        IReadOnlyCollection<string> groups,
        CancellationToken stop)
    {
        FailIfAsked();

        var name = by switch
        {
            "sid" => Sids.FirstOrDefault(pair => pair.Value == value).Key,
            "email" => Emails.FirstOrDefault(pair => string.Equals(pair.Value, value, StringComparison.OrdinalIgnoreCase)).Key,
            "account" => Groups.Keys.FirstOrDefault(key => string.Equals(key, value, StringComparison.OrdinalIgnoreCase)),
            _ => null,
        };
        var isUsable = name is not null && !Disabled.Contains(name) && Groups.ContainsKey(name);
        return Task.FromResult(isUsable ? UserOf(name!, groups) : null);
    }

    public Task<DirectoryAccount?> Recheck(
        string domain,
        string host,
        string username,
        IReadOnlyCollection<string> groups,
        CancellationToken stop)
    {
        if (Unreachable || Problem is not null)
        {
            return Task.FromResult<DirectoryAccount?>(null);
        }

        if (!Groups.ContainsKey(username))
        {
            return Task.FromResult<DirectoryAccount?>(new DirectoryAccount(false, false, null, []));
        }

        return Task.FromResult<DirectoryAccount?>(new DirectoryAccount(
            true,
            !Disabled.Contains(username),
            PasswordSet.GetValueOrDefault(username),
            GroupsIn(username, groups)));
    }

    private void FailIfAsked()
    {
        if (Problem is not null)
        {
            throw new DirectoryProblem(Problem);
        }
    }

    private DirectoryUser? UserOf(string name, IReadOnlyCollection<string> groups) =>
        new(name, people[name].Display, GroupsIn(name, groups), PasswordSet.GetValueOrDefault(name));

    private List<string> GroupsIn(string name, IReadOnlyCollection<string> groups) =>
        [.. groups.Where(group => Groups[name].Contains(group, StringComparer.OrdinalIgnoreCase))];
}
