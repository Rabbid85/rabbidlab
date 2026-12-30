namespace RabbidLab.Server;

// the people who signed in, who may sign in, and who an administrator can preview as
public sealed partial class Roles
{
    private const int MostPeople = 2000;

    /// <summary>id, name and color, for a list</summary>
    public static IEnumerable<object> Brief(IEnumerable<Role> roles) =>
        roles.Select(role => new { id = role.Id, name = role.Name, color = role.Color });

    /// <summary>MFA is for everyone</summary>
    public bool NeedsMfa(Who who) => true;

    /// <summary>an AD account has to be in a role, User counts. Local accounts and Windows administrators always may</summary>
    public bool CanSignIn(Who who) => who.Source != SignIn.Directory
        || Read(file => file.Roles.SelectMany(role => role.Members).Any(member => IsActive(member) && Matches(member, who)));

    /// <summary>the AD groups in roles, a sign-in checks the person against these</summary>
    public IReadOnlyList<string> Groups() => Read(file => file.Roles.SelectMany(role => role.Members)
        .Where(member => member.Kind == Member.Group && IsActive(member))
        .Select(member => member.Name)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList());

    /// <summary>why they can't change a local account, null when they can</summary>
    public string? Refuses(string username, Who by) => Read(file => RefusesAccount(file, username, by, "change"));

    private string? RefusesAccount(RolesFile file, string username, Who by, string what)
    {
        var above = file.Roles.Find(role =>
            role.Members.Any(member => member.Kind == Member.Local && Same(member.Name, username) && IsActive(member))
            && !Manages(file, by, role));
        return above is null ? null : $"{username} has the {above.Name} role. Only someone in a higher tier than {above.Name} can {what} this account.";
    }

    /// <summary>a removed local account leaves every role. remove deletes it, and may still say no</summary>
    public string? Forget(string username, Who by, Func<string?> remove)
    {
        lock (store.Gate)
        {
            var file = Fresh();
            if (RefusesAccount(file, username, by, "remove") is { } refused)
            {
                return refused;
            }
            if (file.Roles[0].Members is [{ Kind: Member.Local } last] && Same(last.Name, username))
            {
                return $"{username} is the only member of the Administrator role. Add another member first.";
            }
            if (remove() is { } problem)
            {
                return problem;
            }

            foreach (var role in file.Roles)
            {
                role.Members.RemoveAll(member => member.Kind == Member.Local && Same(member.Name, username));
            }
            file.People.RemoveAll(person => person.Source == SignIn.Local && Same(person.Username, username));
            Save(file);
            return null;
        }
    }

    private static Person? PersonOf(RolesFile file, string source, string username) =>
        file.People.Find(person => person.Source == source && Same(person.Username, username));

    private static Who WhoIs(Person person) => new(person.Source, person.Username, person.Domain, person.Groups);

    /// <summary>someone signed in: keep who they are and the groups they were in</summary>
    public void Seen(Who who, string name)
    {
        lock (store.Gate)
        {
            var file = Fresh();
            var person = PersonOf(file, who.Source, who.Username);
            if (person is null)
            {
                person = new Person { Source = who.Source, Username = who.Username };
                file.People.Add(person);
            }

            person.Name = name;
            person.Domain = who.Domain;
            person.Groups = [.. who.Groups];
            person.LastSignIn = DateTime.UtcNow;
            if (file.People.Count > MostPeople)
            {
                file.People = [.. file.People.OrderByDescending(p => p.LastSignIn).Take(MostPeople)];
            }
            Save(file);
        }
    }

    /// <summary>everyone kept here, by key (UserKeys.PersonOf)</summary>
    public IReadOnlySet<string> Known() => Read(file => file.People.Select(person => UserKeys.PersonOf(WhoIs(person))).ToHashSet());

    /// <summary>who a preview is of, from "role:hr" or "person:ad:jlee". Null when they're gone</summary>
    public Seen? Seen(string id) => Read(file => id.Split(':', 3) switch
    {
        ["role", var role] when file.Roles.Exists(r => r.Id == role) => new Seen(role, null),
        ["person", var source, var username] when PersonOf(file, source, username) is { } person => new Seen(null, WhoIs(person)),
        ["person", SignIn.Local, var username] when accounts.Find(username) is { } account => new Seen(null, new(SignIn.Local, account.Username, null, [])),
        _ => null,
    });

    /// <summary>what a preview is called: the role, or the person and their highest role</summary>
    public (string Name, string? Role) NameOf(Seen seen) => Read<(string, string?)>(file =>
    {
        if (seen.Person is not { } who)
        {
            return (file.Roles.First(role => role.Id == seen.Role).Name, null);
        }

        var name = PersonOf(file, who.Source, who.Username)?.Name;
        return (string.IsNullOrEmpty(name) ? who.Username : name, Mine(file, who)[0].Name);
    });

    /// <summary>everything the asker can preview as, everyone but themselves</summary>
    public object Seeable(IEnumerable<string> localAccounts, Who asker) => Read<object>(file =>
    {
        var signedIn = file.People.Select(person => (Who: WhoIs(person), person.Name));
        var neverSignedIn = localAccounts.Where(username => PersonOf(file, SignIn.Local, username) is null)
            .Select(username => (Who: new Who(SignIn.Local, username, null, []), Name: username));

        return new
        {
            roles = file.Roles.ConvertAll(role => new { id = $"role:{role.Id}", name = role.Name }),
            people = signedIn.Concat(neverSignedIn)
                .Where(person => person.Who.Source != asker.Source || !Same(person.Who.Username, asker.Username))
                .Select(person => new
                {
                    id = $"person:{person.Who.Source}:{person.Who.Username}",
                    name = person.Name.Length > 0 ? person.Name : person.Who.Username,
                    username = person.Who.Username,
                    roles = Mine(file, person.Who).ConvertAll(role => $"role:{role.Id}"),
                })
                .OrderBy(person => person.name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
    });
}
