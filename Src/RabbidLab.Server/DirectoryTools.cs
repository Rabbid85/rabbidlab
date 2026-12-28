using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RabbidLab.Shared;
using RoleMember = RabbidLab.Server.Member;

namespace RabbidLab.Server;

/// <summary>Rabbid Lab's own Active Directory account, kept in directory-tools.json with its password encrypted.</summary>
public sealed class DirectoryToolsFile
{
    public string? Domain { get; set; }
    public string? Account { get; set; }
    public string? Password { get; set; }

    /// <summary>Where it may make and change accounts: the domain, or one OU.</summary>
    public string? Scope { get; set; }

    /// <summary>Where new people go unless someone picks another OU.</summary>
    public string? NewUsers { get; set; }

    /// <summary>Where new groups go; where new people go when not set.</summary>
    public string? NewGroups { get; set; }

    /// <summary>Where new computer accounts go; the domain's Computers container when not set.</summary>
    public string? NewComputers { get; set; }

    /// <summary>The groups every new user is added to.</summary>
    public List<string>? NewUserGroups { get; set; }

    /// <summary>Where an offboarding moves the account, and the share it moves the home folder to, when its job leaves them open.</summary>
    public string? LeaverOu { get; set; }
    public string? ArchiveShare { get; set; }

    /// <summary>Whether Rabbid Lab made the account (and gave it its rights), rather than being given one.</summary>
    public bool Made { get; set; }
    public string? By { get; set; }
    public DateTime? At { get; set; }

    /// <summary>delegated (rights on the scope only) or admin (member of Domain Admins). Unset on accounts from before there were two kinds.</summary>
    public string? Kind { get; set; }

    /// <summary>Rabbid Lab made this domain admin and changes its password itself every 30 days.</summary>
    public bool Rotates { get; set; }

    /// <summary>When Rabbid Lab last set the password; never for a password someone else manages.</summary>
    public DateTime? PasswordSet { get; set; }

    /// <summary>Read as this computer, and nothing changed: not set up yet, or its sign-in is failing (never saved).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ReadOnly { get; set; }

    /// <summary>A copy with something changed: what's loaded is never changed in place.</summary>
    public DirectoryToolsFile With(Action<DirectoryToolsFile> change)
    {
        var copy = (DirectoryToolsFile) MemberwiseClone();
        change(copy);
        return copy;
    }
}

/// <summary>Read-only Active Directory as this computer, until the service account is set up: who turned it on, and when.</summary>
public sealed class DirectoryReadOnlyFile
{
    public bool On { get; set; }
    public string? By { get; set; }
    public DateTime? At { get; set; }
}

/// <summary>State of the directory tools for the page. Kind: delegated, admin, or existing (from before there were two kinds). Problem: why its sign-in fails (rejected, locked, disabled) or null. ReadOnly is on while it fails.</summary>
public sealed record DirectoryToolsState(string Domain, string Account, string Scope, string ScopeName, string NewUsers, string NewUsersName, bool Made, string? By, DateTime? At,
    string NewGroups = "", string NewGroupsName = "", string NewComputers = "", string NewComputersName = "", bool ReadOnly = false,
    string Kind = "delegated", bool Rotates = false, DateTime? PasswordSet = null, DateTime? PasswordNext = null, string? Problem = null, string? ProblemText = null, DateTime? Tested = null,
    IReadOnlyList<AdGroupRef>? NewUserGroups = null, string LeaverOu = "", string LeaverOuName = "", string ArchiveShare = "");

/// <summary>An OU or container. Fixed says why nothing new can go in it (Builtin, Domain Controllers), or is null.</summary>
public sealed record AdOu(string Dn, string Name, string Path, string? Fixed = null);

public sealed record AdGroupRef(string Dn, string Name);

/// <summary>A group: scope (Global, Domain local, Universal), security or distribution, member count.</summary>
public sealed record AdGroup(string Dn, string Name, string? Description, string Where, string Scope = "Global", bool Security = true, int Members = 0, bool MoreMembers = false,
    bool Protected = false, bool System = false, List<AdGroupRef>? Groups = null, string? Email = null, string? Notes = null,
    string? Username = null, string? ManagedBy = null, DateTime? Created = null, DateTime? Changed = null, string? Sid = null);

/// <summary>Someone or something in a group: a person ("user"), a group, a computer, or "other" (a contact, say).</summary>
public sealed record AdMember(string Dn, string Name, string Kind, string? Username, string Where);

/// <summary>A computer's account in the domain.</summary>
public sealed record AdComputer(string Name, string Dn, string Where, string? Host, string? Os, string? OsVersion, string? Description, bool Enabled, bool Controller,
    DateTime? LastSignIn, DateTime? Created, List<AdGroupRef>? Groups = null, string? Location = null,
    string? Username = null, string? ServicePack = null, DateTime? Changed = null, DateTime? PasswordSet = null, string? ManagedBy = null, int Spns = 0,
    string? Sid = null, DateTime? LapsExpires = null, bool Delegation = false, string? Encryption = null);

public sealed record NewAdGroup(string? Name, string? Scope, bool Security, string? Ou, string? Description);

public sealed record AdUser(string Username, string? Name, string? Upn, string? Email, string? Title, string? Description, string Dn, string Where,
    bool Enabled, bool Locked, bool NeverExpires, bool MustChange, bool Protected, bool Service, bool System, DateTime? LastSignIn, DateTime? PasswordSet, DateTime? Created,
    List<AdGroupRef> Groups, string? Department = null, string? Manager = null, DateTime? PasswordExpires = null, DateTime? AccountExpires = null, string? ManagerDn = null,
    string? First = null, string? Last = null, string? Office = null, string? Phone = null, string? Company = null,
    bool Sensitive = false, bool Smartcard = false, bool Reversible = false, bool DesOnly = false, bool NoPreauth = false,
    AdUserMore? More = null);

/// <summary>An account that is locked out (since At, after Wrong passwords), or whose password runs out At.</summary>
public sealed record AccountToHelp(string Username, string? Name, bool Locked, DateTime? At, int? Wrong = null);

/// <summary>The rest of what Active Directory Users and Computers shows for a user, for the list's other columns.</summary>
public sealed record AdUserMore(string? Initials, string? Mobile, string? IpPhone, string? Fax, string? Street, string? City, string? State, string? PostalCode,
    string? Country, string? EmployeeId, string? EmployeeNumber, string? EmployeeType, string? HomeFolder, string? HomeDrive, string? ProfilePath,
    string? LogonScript, string? WebPage, string? Notes, DateTime? Changed, int? BadPasswords, DateTime? LastBadPassword, int? Logons, string? Sid,
    bool NoPasswordNeeded, bool Delegation, List<string> Aliases, Dictionary<string, string> Custom);

/// <summary>The OUs to pick from while setting up, read with the admin sign-in given.</summary>
public sealed record SetupLook(string Domain, string BaseDn, List<AdOu> Places, string AccountOu, string Account);

/// <summary>Kind is delegated (the default) or admin. Existing: the account signs in itself, and isn't made.</summary>
public sealed record SetupForm(string? Domain, string? Username, string? Password, bool Existing, string? Account, string? Ou, string? Scope, string? Kind = null);

/// <summary>Read-only Active Directory as this computer, on or off.</summary>
public sealed record ReadOnlyForm(bool On);

public sealed record NewAdUser(string? First, string? Last, string? Display, string? Username, string? Ou, string? Password, bool MustChange, bool Enabled, bool NeverExpires,
    string? Description, string? Email, string? Title, List<string>? Groups);

/// <summary>Something the tools couldn't do, said for the page, with the HTTP status to send it with.</summary>
public sealed class ToolProblem(string message, int status = StatusCodes.Status400BadRequest) : Exception(message)
{
    public int Status { get; } = status;
}

public interface IDirectoryTools
{
    /// <summary>The domain to suggest when setting up: the one people sign in with, or this computer's.</summary>
    string? Domain { get; }

    /// <summary>What it works with, or null until it's set up.</summary>
    DirectoryToolsState? State();

    /// <summary>Until it's set up: what the pages work with while reading as this computer, or null where that can't be.</summary>
    DirectoryToolsState? Reading();

    /// <summary>Whether this server could read Active Directory as itself.</summary>
    bool CanReadHere { get; }

    /// <summary>Turns read-only as this server on or off, for the whole server.</summary>
    void ReadHere(bool on, string by);

    Task<SetupLook> Look(string? domain, string username, string password, CancellationToken stop);

    /// <summary>Makes Rabbid Lab's account (or takes one it's given) and keeps it. A warning, when there's something to say.</summary>
    Task<string?> Connect(SetupForm form, string by, CancellationToken stop);

    void Disconnect();

    Task SetNewUsers(string dn, CancellationToken stop);

    /// <summary>Default OU for New user (users), New group (groups), New computer (computers) or offboarded users (leavers, which can be empty).</summary>
    Task SetNewPlace(string kind, string dn, CancellationToken stop);

    /// <summary>The groups every new user is added to.</summary>
    Task SetNewUserGroups(IReadOnlyList<string> groups, CancellationToken stop);

    /// <summary>The share an offboarding moves home folders to, or empty.</summary>
    void SetArchiveShare(string share);

    Task<List<AdOu>> Places(CancellationToken stop);

    /// <summary>The people in scope. More when Active Directory had more than it sent.</summary>
    Task<(List<AdUser> Users, bool More)> Users(CancellationToken stop);

    Task<AdUser> User(string username, CancellationToken stop);

    /// <summary>The enabled accounts that are locked out, and the ones whose password ran out in the last days or does in the next.</summary>
    Task<List<AccountToHelp>> ToHelp(int days, CancellationToken stop);

    Task<(List<AdGroup> Groups, bool More)> Groups(string? search, CancellationToken stop);

    /// <summary>The new account, and what didn't work (a group it couldn't join), if anything.</summary>
    Task<(AdUser User, string? Warning)> Create(NewAdUser form, string password, CancellationToken stop);

    Task Password(string username, string password, bool mustChange, CancellationToken stop);

    Task Unlock(string username, CancellationToken stop);

    Task Enable(string username, bool on, CancellationToken stop);

    /// <summary>What didn't work, if anything.</summary>
    Task<string?> ChangeGroups(string username, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop);

    Task Delete(string username, CancellationToken stop);

    /// <summary>The group's own members (not those of groups inside it), those who have it as primary group included.</summary>
    Task<(List<AdMember> Members, bool More)> Members(string group, CancellationToken stop);

    Task<AdGroup> CreateGroup(NewAdGroup form, CancellationToken stop);

    /// <summary>What didn't work, if anything.</summary>
    Task<string?> ChangeMembers(string group, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop);

    Task DeleteGroup(string group, CancellationToken stop);

    Task<(List<AdComputer> Computers, bool More)> Computers(CancellationToken stop);

    Task EnableComputer(string name, bool on, CancellationToken stop);

    Task DeleteComputer(string name, CancellationToken stop);

    /// <summary>People, groups and computers whose names match, to put in a group.</summary>
    Task<List<AdMember>> Find(string? search, CancellationToken stop);
}

/// <summary>Generated passwords: random, with every character class the usual complexity rules want, and no look-alike characters.</summary>
public static class Passwords
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "!#$%*+-=?@^_";

    public static string Make(int length = 16)
    {
        string[] sets = [Upper, Lower, Digits, Symbols];
        var all = string.Concat(sets);
        var chars = sets.Select(s => s[RandomNumberGenerator.GetInt32(s.Length)])
            .Concat(Enumerable.Range(0, Math.Max(0, length - sets.Length)).Select(_ => all[RandomNumberGenerator.GetInt32(all.Length)])).ToArray();
        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }
}

/// <summary>Creates and changes AD accounts as Rabbid Lab's service account. A domain admin signs in once; Rabbid Lab creates svc-rabbidlab, delegates it rights on the domain or one OU, and keeps only that. Scope is checked here too.</summary>
public sealed partial class DirectoryTools(DataFolder folder, SettingsStore secrets, Accounts accounts, IDomainFinder finder, LdapOpener? opener = null)
    : IDirectoryTools, IDirectoryExtras, IDisposable
{
    private const int NormalAccount = 0x200;
    private const int Disabled = 0x2;
    private const int DontExpire = 0x10000;
    private const int NotDelegated = 0x100000;
    private const int LockedOut = 0x10;
    private const int ReversiblePassword = 0x80;
    private const int SmartcardRequired = 0x40000;
    private const int DesKeysOnly = 0x200000;
    private const int PasswordNotRequired = 0x20;
    private const int NoPreauthNeeded = 0x400000;
    private const int Limit = 1000; // the most Active Directory sends without paging
    private const string NeedsLdaps = "Active Directory sets passwords only over an encrypted connection (LDAPS or StartTLS), and this connection is not encrypted. In Docker, install a certificate on the domain controllers that this computer trusts.";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static readonly string[] UserAttributes = ["sAMAccountName", "displayName", "userPrincipalName", "mail", "title", "description",
        "userAccountControl", "msDS-User-Account-Control-Computed", "lockoutTime", "lastLogonTimestamp", "pwdLastSet", "whenCreated", "memberOf", "adminCount", "isCriticalSystemObject",
        "department", "manager", "accountExpires", "msDS-UserPasswordExpiryTimeComputed", "givenName", "sn", "physicalDeliveryOfficeName", "telephoneNumber", "company",
        // The rest of the user's tabs in Active Directory Users and Computers, for the other columns.
        "initials", "mobile", "ipPhone", "facsimileTelephoneNumber", "streetAddress", "l", "st", "postalCode", "co", "employeeID", "employeeNumber", "employeeType",
        "homeDirectory", "homeDrive", "profilePath", "scriptPath", "wWWHomePage", "info", "whenChanged", "badPwdCount", "badPasswordTime", "logonCount", "objectSid",
        "proxyAddresses", "objectGUID", .. Enumerable.Range(1, 15).Select(i => $"extensionAttribute{i}")];

    private static readonly string[] GroupAttributes = ["cn", "sAMAccountName", "description", "groupType", "member", "adminCount", "isCriticalSystemObject", "objectSid", "memberOf", "mail", "info",
        "managedBy", "whenCreated", "whenChanged", "objectGUID"];

    private static readonly string[] ComputerAttributes = ["cn", "dNSHostName", "operatingSystem", "operatingSystemVersion", "description", "userAccountControl",
        "lastLogonTimestamp", "whenCreated", "memberOf", "location",
        "sAMAccountName", "operatingSystemServicePack", "whenChanged", "pwdLastSet", "managedBy", "servicePrincipalName", "objectSid",
        "ms-Mcs-AdmPwdExpirationTime", "msLAPS-PasswordExpirationTime", "msDS-SupportedEncryptionTypes", "objectGUID"];

    private static readonly string[] MemberAttributes = ["objectClass", "sAMAccountName", "displayName", "cn"];

    // RIDs of the default primary groups: Domain Users, Domain Guests, Domain Computers, Domain Controllers, Read-only Domain Controllers.
    private static readonly long[] PrimaryRids = [513, 514, 515, 516, 521];

    private readonly string file = System.IO.Path.Combine(folder.Path, "directory-tools.json");
    private readonly LdapOpener open = opener ?? Ldap.Open;
    private readonly Lock gate = new();
    private DirectoryToolsFile? loaded;
    private LdapPool? pool;

    public string? Domain => accounts.Directory?.Domain ?? ActiveDirectory.ThisDomain();

    /// <summary>Before the service account is set up, AD is read as the computer account and every change is refused. Null where that isn't possible: tests, Docker, a non-domain server.</summary>
    public Func<string, string, CancellationToken, Task<ILdap?>>? AsComputer { get; set; } =
        opener is null && OperatingSystem.IsWindows() && !Product.InContainer ? Ldap.OpenAnonymous : null;

    public DirectoryToolsState? State()
    {
        var f = Load();
        return f.Account is null || f.Domain is null || f.Scope is null ? null : StateOf(f);
    }

    /// <summary>Read-only as this computer, when someone who can set up the service account turned it on.</summary>
    public DirectoryToolsState? Reading() => State() is null && ReadOnlyFile() is { } f ? StateOf(f) : null;

    /// <summary>Whether this server could read Active Directory as itself: Windows, in a domain.</summary>
    public bool CanReadHere => AsComputer is not null && ComputerDomain() is { Length: > 0 };

    private readonly JsonFile<DirectoryReadOnlyFile> readOnly = folder.Json<DirectoryReadOnlyFile>("directory-read-only.json", Json);

    /// <summary>Turns read-only on or off for the whole server (Not now on the setup card, Settings to turn it off).</summary>
    public void ReadHere(bool on, string by)
    {
        lock (readOnly.Gate)
        {
            readOnly.Save(new DirectoryReadOnlyFile { On = on, By = by, At = DateTime.UtcNow });
        }
        pool?.Flush();
    }

    private bool ReadingHere()
    {
        lock (readOnly.Gate)
        {
            return readOnly.Read().On;
        }
    }

    /// <summary>What everyone without the right to set up the service account is told while it's read-only.</summary>
    public static string OnlyAdminsText => $"The Active Directory service account is not configured. An admin with permission to configure it must set it up first.";

    private DirectoryToolsState StateOf(DirectoryToolsFile f)
    {
        var baseDn = BaseOf(f.Domain!);
        var newUsers = NewUsersOf(f);
        var newGroups = NewGroupsOf(f);
        var newComputers = NewComputersOf(f);
        // Its own account failing to sign in reads as this computer too, but it is still set up.
        var bad = !f.ReadOnly && Broken ? health : null;
        return new DirectoryToolsState(f.Domain!, f.Account!, f.Scope!, ScopeName(f.Scope!, baseDn, f.Domain!), newUsers, ScopeName(newUsers, baseDn, f.Domain!), f.Made, f.By, f.At,
            newGroups, ScopeName(newGroups, baseDn, f.Domain!), newComputers, ScopeName(newComputers, baseDn, f.Domain!), f.ReadOnly || bad is not null,
            f.Kind ?? (f.Made ? "delegated" : "existing"), f.Rotates, f.PasswordSet, f.Rotates ? (f.PasswordSet ?? f.At) + PasswordLife : null, bad?.State, bad?.Text,
            f.ReadOnly ? null : health?.At, [.. (f.NewUserGroups ?? []).Select(g => new AdGroupRef(g, Ldap.Name(g)))],
            f.LeaverOu ?? "", f.LeaverOu is null ? "" : ScopeName(f.LeaverOu, baseDn, f.Domain!), f.ArchiveShare ?? "");
    }

    /// <summary>The domain this computer is in (tests give one).</summary>
    public Func<string?> ComputerDomain { get; set; } = ActiveDirectory.ThisDomain;

    /// <summary>The whole of this computer's domain, read as the computer account: what Ready returns in read-only mode before setup.</summary>
    private DirectoryToolsFile? ReadOnlyFile() => AsComputer is not null && ComputerDomain() is { Length: > 0 } domain && ReadingHere()
        ? new DirectoryToolsFile { Domain = domain, Account = Environment.MachineName.ToUpperInvariant() + "$", Scope = BaseOf(domain), ReadOnly = true }
        : null;

    /// <summary>What a change says while Active Directory is only read.</summary>
    public static string ReadOnlyText => $"Active Directory is read-only until the service account is configured. Configure the service account to make changes.";

    public async Task<SetupLook> Look(string? domain, string username, string password, CancellationToken stop)
    {
        var d = Clean(domain) ?? Domain ?? throw new ToolProblem("Enter the domain name, for example amw.com.");
        using var ldap = await open(d, await Host(d, stop), username, password, stop) ?? throw new ToolProblem("The username or password is incorrect.");
        var places = await PlacesIn(ldap, ldap.BaseDn, stop);
        var service = places.FirstOrDefault(p => p.Name.Equals("Service Accounts", StringComparison.OrdinalIgnoreCase));
        return new SetupLook(d, ldap.BaseDn, places, service?.Dn ?? $"CN=Users,{ldap.BaseDn}", "svc-rabbidlab");
    }

    public async Task<string?> Connect(SetupForm form, string by, CancellationToken stop)
    {
        var domain = Clean(form.Domain) ?? Domain ?? throw new ToolProblem("Enter the domain name, for example amw.com.");
        var host = await Host(domain, stop);
        var username = form.Username?.Trim() ?? "";
        var password = form.Password ?? "";
        var name = form.Account?.Trim() ?? "";
        if (!form.Existing && BadName(name) is { } bad)
        {
            throw new ToolProblem(bad);
        }
        using var ldap = await open(domain, host, username, password, stop) ?? throw new ToolProblem("The username or password is incorrect.");
        var signedIn = Ldap.Account(username);
        var admin = form.Kind == "admin";
        if (form.Existing)
        {
            // Kept under the name Active Directory signed in, not the one typed.
            var me = await Ldap.Bound(ldap, username, ["sAMAccountName"], stop) ?? throw new ToolProblem($"{signedIn} signed in, but the account was not found in {domain}.");
            var sam = me.Text("sAMAccountName") ?? signedIn;
            if (admin)
            {
                if (!await IsDomainAdmin(ldap, me.Dn, stop))
                {
                    throw new ToolProblem($"{sam} is not a member of Domain Admins in {domain}. Enter a domain admin account, or select Delegated.");
                }
                // Its owner manages the password: Rabbid Lab keeps it and never changes it.
                Connected(new DirectoryToolsFile { Domain = domain, Account = sam, Password = secrets.Encrypt(password), Scope = ldap.BaseDn, Kind = "admin", By = by, At = DateTime.UtcNow });
                return null;
            }
            var scope = await Place(ldap, form.Scope, ldap.BaseDn, stop);
            // Whether it may make users there: Active Directory works that out for whoever asks.
            var can = (await ldap.Find(scope, "(objectClass=*)", false, ["allowedChildClassesEffective"], 1, stop)).FirstOrDefault()?.Texts("allowedChildClassesEffective")
                .Contains("user", StringComparer.OrdinalIgnoreCase) == true;
            Connected(new DirectoryToolsFile { Domain = domain, Account = sam, Password = secrets.Encrypt(password), Scope = scope, Made = false, By = by, At = DateTime.UtcNow });
            return can ? null : $"{sam} does not have permission to create accounts in {ScopeName(scope, ldap.BaseDn, domain)}. Accounts can be listed, but creating them fails until that permission is delegated.";
        }

        if (!ldap.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }
        if (await Taken(ldap, name, stop))
        {
            throw new ToolProblem($"An account named {name} already exists in {domain}. Enter a different name, or use an existing account.");
        }
        var ou = await Into(ldap, form.Ou, $"CN=Users,{ldap.BaseDn}", stop);
        // A domain admin has the whole domain; a delegated account only what it's given.
        var where = admin ? ldap.BaseDn : await Place(ldap, form.Scope, ldap.BaseDn, stop);
        var admins = admin ? await DomainAdmins(ldap, stop) : null;
        var dn = $"CN={Ldap.Escape(name)},{ou}";
        var secret = Passwords.Make(64);
        try
        {
            await ldap.Add(dn, new Dictionary<string, object[]>
            {
                ["objectClass"] = ["user"],
                ["sAMAccountName"] = [name],
                ["userPrincipalName"] = [$"{name}@{domain}"],
                ["displayName"] = [Product.Name],
                ["description"] = [$"{Product.Name} service account. {(admin ? "A domain admin: its password is changed by the server every 30 days." : "Manages users, groups and computers.")} Created by {signedIn} on {DateTime.UtcNow:yyyy-MM-dd}."],
                ["userAccountControl"] = [(NormalAccount | Disabled).ToString(CultureInfo.InvariantCulture)],
            }, stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code == LdapRefused.InsufficientRights ? $"Access denied. {signedIn} does not have permission to create accounts in {Ldap.Path(ou, ldap.BaseDn)}. Sign in as a domain admin." : Said(e, signedIn));
        }
        try
        {
            await ldap.Modify(dn, [new(LdapChange.Replace, "unicodePwd", Ldap.Password(secret))], stop);
            await ldap.Modify(dn, [new(LdapChange.Replace, "userAccountControl", (NormalAccount | DontExpire | NotDelegated).ToString(CultureInfo.InvariantCulture))], stop);
            if (admins is not null)
            {
                await ldap.Modify(admins.Dn, [new(LdapChange.Add, "member", dn)], stop);
            }
            else
            {
                var sid = (await ldap.Find(dn, "(objectClass=*)", false, ["objectSid"], 1, stop)).FirstOrDefault()?.Bytes("objectSid")
                    ?? throw new ToolProblem($"{name} was created, but its SID could not be read.");
                var dacl = await ldap.ReadDacl(where, stop) ?? throw new ToolProblem($"Access denied. {signedIn} cannot read the permissions on {ScopeName(where, ldap.BaseDn, domain)}. Sign in as a domain admin.");
                await ldap.WriteDacl(where, Dacl.Grant(dacl, Dacl.Delegation(sid)), stop);
            }
            var now = DateTime.UtcNow;
            Connected(new DirectoryToolsFile { Domain = domain, Account = name, Password = secrets.Encrypt(secret), Scope = where, Made = true, By = by, At = now,
                Kind = admin ? "admin" : "delegated", Rotates = admin, PasswordSet = now });
        }
        catch (Exception e)
        {
            // Half made is no use, whatever stopped it (a closed page included): it goes again, and nothing is kept.
            await Undo(ldap, dn);
            if (e is LdapRefused r)
            {
                throw new ToolProblem(r.Code != LdapRefused.InsufficientRights ? Said(r, signedIn)
                    : admin ? $"Access denied. {signedIn} cannot add {name} to Domain Admins. Sign in as a domain admin."
                    : $"Access denied. {signedIn} cannot delegate permissions on {ScopeName(where, ldap.BaseDn, domain)} to {name}. Sign in as a domain admin.");
            }
            if (e is FormatException)
            {
                throw new ToolProblem($"Could not change the permissions on {ScopeName(where, ldap.BaseDn, domain)}: {e.Message}");
            }
            throw;
        }
        return null;
    }

    public void Disconnect()
    {
        lock (gate)
        {
            File.Delete(file);
            loaded = new();
            health = null;
        }
        pool?.Flush();
    }

    public Task SetNewUsers(string dn, CancellationToken stop) => SetNewPlace("users", dn, stop);

    /// <summary>Where New user, New group or New computer puts things, and an offboarding moves users, unless another OU is picked.</summary>
    public async Task SetNewPlace(string kind, string dn, CancellationToken stop)
    {
        var f = Ready();
        if (kind == "leavers" && Words.Blank(dn) is null)
        {
            Keep(f, x => x.LeaverOu = null);
            return;
        }
        using var ldap = await Open(stop);
        var place = await Into(ldap, dn, kind == "groups" ? NewGroupsOf(f) : kind == "computers" ? NewComputersOf(f) : NewUsersOf(f), stop);
        if (!Ldap.Under(place, f.Scope!))
        {
            var scope = ScopeName(f.Scope!, ldap.BaseDn, f.Domain!);
            throw new ToolProblem(kind == "leavers" ? $"The service account can only move users within {scope}." : $"The service account can only create {(kind == "groups" ? "groups" : kind == "computers" ? "computers" : "users")} in {scope}.");
        }
        Keep(f, x =>
        {
            x.NewUsers = kind is "users" ? place : x.NewUsers;
            x.NewGroups = kind is "groups" ? place : x.NewGroups;
            x.NewComputers = kind is "computers" ? place : x.NewComputers;
            x.LeaverOu = kind is "leavers" ? place : x.LeaverOu;
        });
    }

    public async Task SetNewUserGroups(IReadOnlyList<string> groups, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var kept = new List<string>();
        foreach (var g in Listed(groups))
        {
            // One that was deleted or can't be changed is refused only when it is added, so the others can still be removed.
            kept.Add((f.NewUserGroups ?? []).Contains(g, StringComparer.OrdinalIgnoreCase) ? g : (await ChangeableGroup(ldap, f, g, stop)).Dn);
        }
        Keep(f, x => x.NewUserGroups = kept.Count > 0 ? kept : null);
    }

    public void SetArchiveShare(string share)
    {
        var path = Words.Blank(share)?.TrimEnd('\\');
        if (path is not null)
        {
            HomeFolders.Check(path, share: true);
        }
        Keep(Ready(), x => x.ArchiveShare = path);
    }

    /// <summary>Saves a default, unless the account it was checked against was changed in between.</summary>
    private void Keep(DirectoryToolsFile f, Action<DirectoryToolsFile> change)
    {
        lock (gate)
        {
            // Read again under the lock: a disconnect or new setup since then must not be undone by this save.
            var now = Load();
            if (now.Account != f.Account || now.Domain != f.Domain || now.Scope != f.Scope)
            {
                throw new ToolProblem("The service account was changed while saving. Try again.", StatusCodes.Status409Conflict);
            }
            Save(now.With(change), keepConnections: true);
        }
    }

    public async Task<List<AdOu>> Places(CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var places = new List<AdOu>();
        var top = Ready().Scope!;
        foreach (var root in Roots(top))
        {
            try
            {
                places.AddRange(await PlacesIn(ldap, root, stop));
            }
            catch (LdapRefused e) when (e.Code == LdapRefused.NoSuchObject && root != top)
            {
                // An OU in a role's scope that's gone from Active Directory.
            }
        }
        return places;
    }

    public async Task<(List<AdUser> Users, bool More)> Users(CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var rows = await Look(ldap, f.Scope!, "(&(objectCategory=person)(objectClass=user))", UserAttributes, Limit, stop);
        var users = rows.Select(r => Person(r, ldap.BaseDn, f.Account!)).OrderBy(u => u.Name ?? u.Username, StringComparer.OrdinalIgnoreCase).ToList();
        return (users, rows.Count >= Limit);
    }

    public async Task<List<AccountToHelp>> ToHelp(int days, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        string[] read = ["sAMAccountName", "displayName", "userAccountControl", "msDS-User-Account-Control-Computed", "lockoutTime", "badPwdCount", "isCriticalSystemObject", "msDS-UserPasswordExpiryTimeComputed"];
        const string Expires = "(!(userAccountControl:1.2.840.113556.1.4.803:=65536))(pwdLastSet>=1)";
        var locked = await Look(ldap, f.Scope!, $"(&{People}{Enabled}(lockoutTime>=1))", read, Limit, stop);
        var expiring = await Look(ldap, f.Scope!, $"(&{People}{Enabled}{Expires})", read, Limit, stop);
        // More people than Active Directory sends at once: only the ones whose password is about as old as the domain lets it get.
        if (expiring.Count >= Limit && (await ldap.Find(ldap.BaseDn, "(objectClass=*)", false, ["maxPwdAge"], 1, stop)).FirstOrDefault()?.Number("maxPwdAge") is < 0 and > long.MinValue and var age)
        {
            string Set(int from) => (DateTime.UtcNow.AddDays(from).ToFileTimeUtc() + age).ToString(CultureInfo.InvariantCulture);
            expiring = await Look(ldap, f.Scope!, $"(&{People}{Enabled}{Expires}(pwdLastSet>={Set(-days)})(pwdLastSet<={Set(days)}))", read, Limit, stop);
        }
        var (since, until) = (DateTime.UtcNow.AddDays(-days), DateTime.UtcNow.AddDays(days));
        return [.. locked.Select(r => (Row: r, Who: Person(r, ldap.BaseDn, f.Account!))).Where(x => x.Who is { Locked: true, Enabled: true, System: false })
                .Select(x => new AccountToHelp(x.Who.Username, x.Who.Name, true, FileTime(x.Row.Number("lockoutTime")), x.Who.More?.BadPasswords))
            .Concat(expiring.Select(r => Person(r, ldap.BaseDn, f.Account!)).Where(u => u is { Enabled: true, System: false, PasswordExpires: { } at } && at >= since && at <= until)
                .Select(u => new AccountToHelp(u.Username, u.Name, false, u.PasswordExpires)))
            .DistinctBy(a => a.Username, StringComparer.OrdinalIgnoreCase).OrderByDescending(a => a.Locked).ThenBy(a => a.At)];
    }

    public async Task<AdUser> User(string username, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var row = await Find(ldap, f.Scope!, username, stop);
        Reached(row.Dn);
        return Person(row, ldap.BaseDn, f.Account!);
    }

    public async Task<(List<AdGroup> Groups, bool More)> Groups(string? search, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var rows = await Look(ldap, ldap.BaseDn, $"(&(objectCategory=group){Match(search, "cn", "sAMAccountName", "description")})", GroupAttributes, Limit, stop);
        // Members by primary group aren't in the member attribute, so they are counted separately. Skipped for searches: pickers don't show counts.
        var primary = new Dictionary<long, int>();
        if (rows.Count > 0 && string.IsNullOrWhiteSpace(search))
        {
            var others = string.Concat(PrimaryRids.Select(rid => $"(!(primaryGroupID={rid}))"));
            foreach (var r in await ldap.Find(ldap.BaseDn, $"(&(primaryGroupID=*){others})", true, ["primaryGroupID"], Limit, stop))
            {
                if (r.Number("primaryGroupID") is { } rid)
                {
                    primary[rid] = primary.GetValueOrDefault(rid) + 1;
                }
            }
            foreach (var rid in rows.Select(Rid).OfType<long>().Where(PrimaryRids.Contains).Distinct())
            {
                primary[rid] = (await ldap.Find(ldap.BaseDn, $"(primaryGroupID={rid})", true, ["cn"], Limit, stop)).Count;
            }
        }
        var groups = rows.Select(r =>
        {
            var g = Group(r, ldap.BaseDn);
            return Rid(r) is { } rid && primary.TryGetValue(rid, out var n) && n > 0 ? g with { Members = g.Members + n, MoreMembers = g.MoreMembers || n >= Limit } : g;
        }).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return (groups, rows.Count >= Limit);
    }

    public async Task<(List<AdMember> Members, bool More)> Members(string group, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var dn = Inside(group, ldap.BaseDn);
        var found = (await ldap.Find(dn, "(objectClass=group)", false, ["objectSid"], 1, stop)).FirstOrDefault()
            ?? throw new ToolProblem("The group no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        Reached(found.Dn);
        var member = $"(memberOf={ActiveDirectory.Escape(found.Dn)})";
        var rows = await ldap.Find(ldap.BaseDn, Rid(found) is { } rid ? $"(|{member}(primaryGroupID={rid}))" : member, true, MemberAttributes, Limit, stop);
        return ([.. rows.Select(r => Member(r, ldap.BaseDn)).OrderBy(m => m.Kind != "user").ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)], rows.Count >= Limit);
    }

    public async Task<AdGroup> CreateGroup(NewAdGroup form, CancellationToken stop)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > 64 || name.IndexOfAny(AccountOrder.NotInNames) >= 0 || name.EndsWith('.'))
        {
            throw new ToolProblem("Group names can be up to 64 characters and cannot contain \" / \\ [ ] : ; | = , + * ? < > or @.");
        }
        Unclaimed(name, group: true);
        using var ldap = await Open(stop);
        var f = Ready();
        var ou = await Into(ldap, form.Ou, NewGroupsOf(f), stop);
        if (!Ldap.Under(ou, f.Scope!))
        {
            throw new ToolProblem($"The service account can only create groups in {ScopeName(f.Scope!, ldap.BaseDn, f.Domain!)}.");
        }
        Reached(ou);
        if (await Taken(ldap, name, stop))
        {
            throw new ToolProblem($"An object named {name} already exists in {f.Domain}.");
        }
        // groupType: 2 global, 4 domain local, 8 universal; the top bit makes it a security group.
        var type = (form.Scope?.ToLowerInvariant()) switch { "universal" => 8, "local" => 4, _ => 2 } | (form.Security ? unchecked((int) 0x80000000) : 0);
        var dn = $"CN={Ldap.Escape(name)},{ou}";
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["group"],
            ["sAMAccountName"] = [name],
            ["groupType"] = [type.ToString(CultureInfo.InvariantCulture)],
        };
        if (Words.Blank(form.Description) is { } about)
        {
            attributes["description"] = [about];
        }
        try
        {
            await ldap.Add(dn, attributes, stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code == LdapRefused.EntryExists ? $"An object named {name} already exists in {Ldap.Path(ou, ldap.BaseDn)}." : Said(e, f.Account!));
        }
        var made = (await ldap.Find(dn, "(objectClass=*)", false, GroupAttributes, 1, stop)).FirstOrDefault()
            ?? throw new ToolProblem($"{name} was created, but could not be read back.");
        Cannot(Noted(made, "group"), NoUndoCreate("group"), new ChangeStep("Group", ["None"], [$"{name} in {PathIn(ou, ldap.BaseDn, f.Domain!)}"]));
        return Group(made, ldap.BaseDn);
    }

    public async Task<string?> ChangeMembers(string group, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var row = await ChangeableGroup(ldap, f, group, stop);
        var dn = row.Dn;
        var problems = new List<string>();
        var (added, removed) = (new List<string>(), new List<string>());
        foreach (var (members, adding) in new[] { (add, true), (remove, false) })
        {
            foreach (var m in Listed(members))
            {
                var member = Inside(m, ldap.BaseDn);
                var (changed, refused) = await SetMember(ldap, dn, member, adding, stop);
                if (refused is not null)
                {
                    problems.Add(refused.Code == LdapRefused.InsufficientRights ? $"{f.Account} does not have permission to change {Ldap.Name(dn)}" : $"{Ldap.Name(m)}: {refused.Message}");
                    break;
                }
                if (changed)
                {
                    (adding ? added : removed).Add(member);
                }
            }
        }
        NoteMembers(row, added, removed);
        return problems.Count == 0 ? null : string.Join("; ", problems.Distinct()) + ".";
    }

    public async Task DeleteGroup(string group, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var found = await ChangeableGroup(ldap, f, group, stop);
        if (Group(found, ldap.BaseDn) is { Protected: true } or { System: true })
        {
            throw new ToolProblem($"{Ldap.Name(found.Dn)} is a built-in or protected Active Directory group and cannot be deleted.");
        }
        await NoteDelete(ldap, f, found, "group", stop);
        await Remove(ldap, found.Dn, f, stop);
    }

    public async Task<(List<AdComputer> Computers, bool More)> Computers(CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var rows = await Look(ldap, Ready().Scope!, "(objectCategory=computer)", ComputerAttributes, Limit, stop);
        return ([.. rows.Select(r => Computer(r, ldap.BaseDn)).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)], rows.Count >= Limit);
    }

    public async Task EnableComputer(string name, bool on, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var row = await ComputerRow(ldap, f, name, stop);
        var was = (int) (row.Number("userAccountControl") ?? 0x1000);
        var flags = on ? was & ~Disabled : was | Disabled;
        await Change(ldap, row.Dn, [new(LdapChange.Replace, "userAccountControl", flags.ToString(CultureInfo.InvariantCulture))], f, password: false, stop);
        NoteBit(row, "computer", "Account", was, flags, Disabled);
    }

    public async Task DeleteComputer(string name, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var row = await ComputerRow(ldap, f, name, stop);
        await NoteDelete(ldap, f, row, "computer", stop);
        await Remove(ldap, row.Dn, f, stop);
    }

    public async Task<List<AdMember>> Find(string? search, CancellationToken stop)
    {
        var match = Match(search, "cn", "sAMAccountName", "displayName");
        if (match.Length == 0)
        {
            return [];
        }
        using var ldap = await Open(stop);
        var rows = await Look(ldap, ldap.BaseDn, $"(&(|(&(objectCategory=person)(objectClass=user))(objectCategory=group)(objectCategory=computer)){match})", MemberAttributes, 40, stop);
        return [.. rows.Select(r => Member(r, ldap.BaseDn)).OrderBy(m => m.Kind != "user").ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<(AdUser User, string? Warning)> Create(NewAdUser form, string password, CancellationToken stop)
    {
        var username = form.Username?.Trim() ?? "";
        if (BadName(username) is { } bad)
        {
            throw new ToolProblem(bad);
        }
        Unclaimed(username, group: false);
        var first = Words.Blank(form.First);
        var last = Words.Blank(form.Last);
        var display = Words.Blank(form.Display) ?? Words.Blank($"{first} {last}") ?? username;
        if (display.Length > 64)
        {
            throw new ToolProblem("Display names can be up to 64 characters.");
        }
        using var ldap = await Open(stop);
        if (!ldap.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }
        var f = Ready();
        var ou = await Into(ldap, form.Ou, NewUsersOf(f), stop);
        if (!Ldap.Under(ou, f.Scope!))
        {
            throw new ToolProblem($"The service account can only create users in {ScopeName(f.Scope!, ldap.BaseDn, f.Domain!)}.");
        }
        Reached(ou);
        if (await Taken(ldap, username, stop))
        {
            throw new ToolProblem($"An account named {username} already exists in {f.Domain}.");
        }
        var dn = $"CN={Ldap.Escape(display)},{ou}";
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["user"],
            ["sAMAccountName"] = [username],
            ["userPrincipalName"] = [$"{username}@{f.Domain}"],
            ["displayName"] = [display],
            ["userAccountControl"] = [(NormalAccount | Disabled).ToString(CultureInfo.InvariantCulture)],
        };
        foreach (var (attribute, value) in new[] { ("givenName", first), ("sn", last), ("description", Words.Blank(form.Description)), ("mail", Words.Blank(form.Email)), ("title", Words.Blank(form.Title)) })
        {
            if (value is not null)
            {
                attributes[attribute] = [value];
            }
        }
        try
        {
            await ldap.Add(dn, attributes, stop);
        }
        catch (LdapRefused e) when (e.Code == LdapRefused.EntryExists)
        {
            throw new ToolProblem($"An object named {display} already exists in {Ldap.Path(ou, ldap.BaseDn)}. Enter a different display name.");
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Said(e, f.Account!));
        }
        try
        {
            await ldap.Modify(dn, [new(LdapChange.Replace, "unicodePwd", Ldap.Password(password))], stop);
            var flags = NormalAccount | (form.Enabled ? 0 : Disabled) | (form.NeverExpires ? DontExpire : 0);
            List<LdapMod> rest = [new(LdapChange.Replace, "userAccountControl", flags.ToString(CultureInfo.InvariantCulture))];
            if (form.MustChange && !form.NeverExpires)
            {
                rest.Add(new(LdapChange.Replace, "pwdLastSet", "0"));
            }
            await ldap.Modify(dn, rest, stop);
        }
        catch (Exception e)
        {
            // Whatever stopped it (a closed page included), a disabled account with no password isn't left behind.
            await Undo(ldap, dn);
            if (e is LdapRefused r)
            {
                throw new ToolProblem(Said(r, f.Account!, password: true));
            }
            throw;
        }
        var warning = await Join(ldap, f, dn, form.Groups ?? [], true, stop);
        var made = (await ldap.Find(dn, "(objectClass=*)", false, UserAttributes, 1, stop)).FirstOrDefault()
            ?? throw new ToolProblem($"{username} was created, but could not be read back.");
        Cannot(Noted(made, "user"), NoUndoCreate("user"), new ChangeStep("Account", ["None"], [$"{username} in {PathIn(ou, ldap.BaseDn, f.Domain!)}"]));
        return (Person(made, ldap.BaseDn, f.Account!), warning is null ? null : $"Created {username}, but {char.ToLowerInvariant(warning[0])}{warning[1..]}");
    }

    public async Task Password(string username, string password, bool mustChange, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        if (!ldap.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }
        var f = Ready();
        var user = await Changeable(ldap, f, username, stop, signIn: true);
        List<LdapMod> changes = [new(LdapChange.Replace, "unicodePwd", Ldap.Password(password)), new(LdapChange.Replace, "lockoutTime", "0")];
        if (mustChange)
        {
            changes.Add(new(LdapChange.Replace, "pwdLastSet", "0"));
        }
        await Change(ldap, user.Dn, changes, f, password: true, stop);
        List<ChangeStep> steps = [new("Password", ["Not shown"], ["Not shown"])];
        if (mustChange && user.Number("pwdLastSet") != 0)
        {
            steps.Add(new(FlagNames["mustchange"], ["No"], ["Yes"]));
        }
        Cannot(Noted(user, "user"), NoUndoPassword, [.. steps]);
    }

    public async Task Unlock(string username, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var user = await Changeable(ldap, f, username, stop);
        await Change(ldap, user.Dn, [new(LdapChange.Replace, "lockoutTime", "0")], f, password: false, stop);
        Cannot(Noted(user, "user"), NoUndoUnlock, new ChangeStep("Locked out", [Person(user, ldap.BaseDn, f.Account!).Locked ? "Yes" : "No"], ["No"]));
    }

    public async Task Enable(string username, bool on, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var user = await Changeable(ldap, f, username, stop, signIn: true);
        var was = (int) (user.Number("userAccountControl") ?? NormalAccount);
        var flags = on ? was & ~Disabled : was | Disabled;
        await Change(ldap, user.Dn, [new(LdapChange.Replace, "userAccountControl", flags.ToString(CultureInfo.InvariantCulture))], f, password: false, stop);
        NoteBit(user, "user", "Account", was, flags, Disabled);
    }

    public async Task<string?> ChangeGroups(string username, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var user = await Changeable(ldap, f, username, stop);
        var (added, removed) = (new List<string>(), new List<string>());
        var a = await Join(ldap, f, user.Dn, add, true, stop, added);
        var b = await Join(ldap, f, user.Dn, remove, false, stop, removed);
        NoteGroups(user, "user", added, removed);
        return a is null ? b : b is null ? a : $"{a} {b}";
    }

    public async Task Delete(string username, CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var f = Ready();
        var user = await Changeable(ldap, f, username, stop, signIn: true);
        await NoteDelete(ldap, f, user, "user", stop);
        await Remove(ldap, user.Dn, f, stop);
    }

    public void Dispose() => pool?.Dispose();

    // --- Helpers ---

    /// <summary>A connection signed in as Rabbid Lab's own account, lent from the few kept open. Disposing gives it back.</summary>
    private Task<ILdap> Open(CancellationToken stop)
    {
        lock (gate)
        {
            pool ??= new LdapPool(SignIn);
        }
        return pool.Take(stop);
    }

    private async Task<ILdap> SignIn(CancellationToken stop)
    {
        var f = Ready();
        if (f.ReadOnly)
        {
            try
            {
                var read = await AsComputer!(f.Domain!, await Host(f.Domain!, stop), stop)
                    ?? throw new ToolProblem($"{Environment.MachineName} could not read {f.Domain} with its computer account.", StatusCodes.Status409Conflict);
                return new ReadOnlyLdap(read, Broken ? SignInFailedText : ReadOnlyText);
            }
            catch (DirectoryProblem e)
            {
                throw new ToolProblem(e.Message, StatusCodes.Status503ServiceUnavailable);
            }
        }
        var password = secrets.TryDecrypt(f.Password) ?? throw new ToolProblem("The service account password could not be decrypted on this server. Configure the service account again.", StatusCodes.Status409Conflict);
        try
        {
            return await open(f.Domain!, await Host(f.Domain!, stop), $"{f.Account}@{f.Domain}", password, stop)
                ?? throw new ToolProblem($"{f.Domain} rejected the password for {f.Account}. The password may have changed or the account may be disabled. Configure the service account again.", StatusCodes.Status409Conflict);
        }
        catch (DirectoryProblem e)
        {
            throw new ToolProblem(e.Message, StatusCodes.Status503ServiceUnavailable);
        }
    }

    /// <summary>What's set up, or the problem to send when nothing is.</summary>
    private DirectoryToolsFile Ready()
    {
        var f = Load();
        if (f.Account is not null && f.Domain is not null && f.Scope is not null)
        {
            // While its sign-in fails, lists are read as this computer and every change is refused.
            return Broken && AsComputer is not null ? f.With(x => x.ReadOnly = true) : f;
        }
        var read = ReadOnlyFile() ?? throw new ToolProblem("The Active Directory service account is not configured. Configure it first.", StatusCodes.Status409Conflict);
        // Read-only mode is only for people who can set up the service account, or whose role may see it.
        return Caller.Current is { } c && c.Roles.Allowed(c.Who) is var may && (may.Contains(Permissions.AdConnect) || may.Contains(Permissions.AdReadOnly)) ? read
            : throw new ToolProblem(OnlyAdminsText, StatusCodes.Status403Forbidden);
    }

    // The domain controller sign-in uses, when this is its domain; else the quickest that answers.
    private Task<string> Host(string domain, CancellationToken stop) =>
        finder.Host(domain, accounts.Directory is { } d && d.Domain == domain ? d.Server : null, stop);

    private static async Task<LdapRow> Find(ILdap ldap, string root, string username, CancellationToken stop) =>
        (await ldap.Find(root, $"(&(objectCategory=person)(objectClass=user)(sAMAccountName={ActiveDirectory.Escape(username.Trim())}))", true, UserAttributes, 1, stop)).FirstOrDefault()
        ?? throw new ToolProblem($"The account {username} no longer exists.", StatusCodes.Status404NotFound);

    /// <summary>Finds the user and checks scope. AD refuses what the service account can't do. Rabbid Lab's own account keeps its password and sign-in settings (signIn) so it can't lock itself out.</summary>
    private static async Task<LdapRow> Changeable(ILdap ldap, DirectoryToolsFile f, string username, CancellationToken stop, bool signIn = false)
    {
        var row = await Find(ldap, ldap.BaseDn, username, stop);
        var user = Person(row, ldap.BaseDn, f.Account!);
        InScope(row.Dn, f, ldap.BaseDn);
        await Ranked(ldap, row.Dn, user.Username, null, group: false, stop);
        return signIn && user.Service
            ? throw new ToolProblem($"This is the {Product.Title} service account. Its password and sign-in settings cannot be changed here.")
            : row;
    }

    /// <summary>The group, when it's in scope; built-in ones too.</summary>
    private static async Task<LdapRow> ChangeableGroup(ILdap ldap, DirectoryToolsFile f, string group, CancellationToken stop)
    {
        var row = (await ldap.Find(Inside(group, ldap.BaseDn), "(objectClass=group)", false, GroupAttributes, 1, stop)).FirstOrDefault()
            ?? throw new ToolProblem("The group no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        InScope(row.Dn, f, ldap.BaseDn);
        await Ranked(ldap, row.Dn, row.Text("sAMAccountName"), row.Text("cn") ?? Ldap.Name(row.Dn), group: true, stop);
        return row; // built-in ones too: Active Directory refuses what may not be done
    }

    /// <summary>The computer by name, if in scope and not a DC (DCs are only changed in AD itself).</summary>
    private static async Task<LdapRow> ComputerRow(ILdap ldap, DirectoryToolsFile f, string name, CancellationToken stop)
    {
        var row = (await ldap.Find(ldap.BaseDn, $"(&(objectCategory=computer)(sAMAccountName={ActiveDirectory.Escape(name.Trim().TrimEnd('$'))}$))", true, ComputerAttributes, 1, stop)).FirstOrDefault()
            ?? throw new ToolProblem($"The computer {name} no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        InScope(row.Dn, f, ldap.BaseDn);
        return ((row.Number("userAccountControl") ?? 0) & 0x2000) != 0
            ? throw new ToolProblem($"{name} is a domain controller. Manage domain controllers in Active Directory Users and Computers.")
            : row;
    }

    /// <summary>Throws if the DN is outside the service account's OU or domain, or outside the caller's roles.</summary>
    private static void InScope(string dn, DirectoryToolsFile f, string baseDn)
    {
        if (!Ldap.Under(dn, f.Scope!))
        {
            throw new ToolProblem($"{Ldap.Name(dn)} is outside the service account's scope ({ScopeName(f.Scope!, baseDn, f.Domain!)}) and cannot be changed.");
        }
        Reached(dn);
    }

    /// <summary>Refused when it's outside the OUs the caller's roles cover for what they're doing.</summary>
    private static void Reached(string dn)
    {
        if (Caller.Current?.Reach() is { } reach && !reach.Any(r => Ldap.Under(dn, r)))
        {
            throw new ToolProblem($"{Ldap.Name(dn)} is outside the scope of your roles.", StatusCodes.Status403Forbidden);
        }
    }

    /// <summary>Where the caller may look under a root: the root itself, or the OUs of their roles inside it.</summary>
    private static List<string> Roots(string top) => Caller.Current?.Reach() is not { } reach ? [top]
        : [.. reach.Select(r => Ldap.Under(r, top) ? r : Ldap.Under(top, r) ? top : null).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>A search of everything under a root, kept to what the caller's roles cover.</summary>
    private static async Task<List<LdapRow>> Look(ILdap ldap, string top, string filter, string[] attributes, int limit, CancellationToken stop)
    {
        var rows = new List<LdapRow>();
        foreach (var root in Roots(top))
        {
            try
            {
                rows.AddRange(await ldap.Find(root, filter, true, attributes, limit, stop));
            }
            catch (LdapRefused e) when (e.Code == LdapRefused.NoSuchObject && root != top)
            {
                // An OU in a role's scope that's gone from Active Directory.
            }
        }
        return rows;
    }

    /// <summary>Throws if the account or group is in a role the caller isn't in and doesn't outrank: resetting its password or adding a member would hand over that role. Nested groups count.</summary>
    private static async Task Ranked(ILdap ldap, string dn, string? sam, string? cn, bool group, CancellationToken stop)
    {
        if (Caller.Current?.Outranking() is not { Count: > 0 } above)
        {
            return;
        }
        static bool Same(string? a, string? b) => a is { Length: > 0 } && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        Role? Of(Func<RoleMember, bool> match) => above.FirstOrDefault(r => r.Members.Any(match));
        var role = group ? Of(m => m.Kind == RoleMember.Group && (Same(m.Name, cn) || Same(m.Name, sam)))
            : Of(m => m.Kind == RoleMember.Everyone || (m.Kind == RoleMember.Person && Same(m.Name, sam)));
        var wanted = above.SelectMany(r => r.Members).Where(m => m.Kind == RoleMember.Group).Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (role is null && wanted.Count > 0)
        {
            // tokenGroups is worked out on request from the entry itself: nested groups and the primary group count.
            var tokens = (await ldap.Find(dn, "(objectClass=*)", false, ["tokenGroups"], 1, stop)).FirstOrDefault()?.AllBytes("tokenGroups").ToList() ?? [];
            if (tokens.Count > 0)
            {
                foreach (var g in await ldap.Find(ldap.BaseDn, ActiveDirectory.GroupsFilter(wanted), true, ["objectSid", "cn", "sAMAccountName"], Limit, stop))
                {
                    if (g.Bytes("objectSid") is { } sid && tokens.Any(t => t.AsSpan().SequenceEqual(sid)))
                    {
                        role ??= Of(m => m.Kind == RoleMember.Group && (Same(m.Name, g.Text("cn")) || Same(m.Name, g.Text("sAMAccountName"))));
                    }
                }
            }
        }
        if (role is not null)
        {
            throw new ToolProblem(group
                ? $"{cn ?? Ldap.Name(dn)} grants the {role.Name} role. Only someone in a higher tier than {role.Name} can change this group."
                : $"{sam ?? Ldap.Name(dn)} has the {role.Name} role. Only someone in a higher tier than {role.Name} can change this account.", StatusCodes.Status403Forbidden);
        }
    }

    /// <summary>Ranked, for something only known by its DN: users and groups are checked, anything else passes.</summary>
    private static async Task Ranked(ILdap ldap, string dn, CancellationToken stop)
    {
        if (Caller.Current?.Outranking() is not { Count: > 0 })
        {
            return;
        }
        var row = (await ldap.Find(dn, "(objectClass=*)", false, ["objectClass", "sAMAccountName", "cn"], 1, stop)).FirstOrDefault();
        if (row is not null && KindOf(row) is var kind and ("user" or "group"))
        {
            await Ranked(ldap, dn, row.Text("sAMAccountName"), row.Text("cn") ?? Ldap.Name(dn), kind == "group", stop);
        }
    }

    /// <summary>Throws if a role at or above the caller's tier names this account or group: creating one with that name would put its creator in the role. Null checks both kinds.</summary>
    private static void Unclaimed(string name, bool? group)
    {
        if (Caller.Current?.Outranking() is not { Count: > 0 } above)
        {
            return;
        }
        var role = above.FirstOrDefault(r => r.Members.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)
            && ((m.Kind == RoleMember.Group && group != false) || (m.Kind == RoleMember.Person && group != true))));
        if (role is not null)
        {
            throw new ToolProblem($"{name} is a member of the {role.Name} role. Only someone in a higher tier than {role.Name} can create an object with this name or rename one to it.", StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<bool> Taken(ILdap ldap, string sam, CancellationToken stop) =>
        (await ldap.Find(ldap.BaseDn, $"(sAMAccountName={ActiveDirectory.Escape(sam)})", true, ["sAMAccountName"], 1, stop)).Count > 0;

    /// <summary>A filter matching the search anywhere in any of the attributes; empty without a search.</summary>
    private static string Match(string? search, params string[] attributes)
    {
        var s = ActiveDirectory.Escape(search?.Trim() ?? "");
        return s.Length == 0 ? "" : "(|" + string.Concat(attributes.Select(a => $"({a}=*{s}*)")) + ")";
    }

    private static IEnumerable<string> Listed(IEnumerable<string> names) => names.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase);

    private static async Task Change(ILdap ldap, string dn, IReadOnlyList<LdapMod> changes, DirectoryToolsFile f, bool password, CancellationToken stop)
    {
        try
        {
            await ldap.Modify(dn, changes, stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Said(e, f.Account!, password));
        }
    }

    private static async Task Remove(ILdap ldap, string dn, DirectoryToolsFile f, CancellationToken stop)
    {
        try
        {
            await ldap.Delete(dn, stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Said(e, f.Account!));
        }
    }

    /// <summary>Takes away an account that was only half made. If that fails too it stays, turned off.</summary>
    private static async Task Undo(ILdap ldap, string dn)
    {
        try
        {
            await ldap.Delete(dn, CancellationToken.None);
        }
        catch (Exception e) when (e is LdapRefused or DirectoryProblem or ToolProblem)
        {
            // The first problem is the one to report.
        }
    }

    /// <summary>Adds or removes one group member. Returns whether it changed anything, or AD's refusal.</summary>
    private static async Task<(bool Changed, LdapRefused? Refused)> SetMember(ILdap ldap, string group, string member, bool add, CancellationToken stop)
    {
        try
        {
            await ldap.Modify(group, [new(add ? LdapChange.Add : LdapChange.Delete, "member", member)], stop);
            return (true, null);
        }
        catch (LdapRefused e) when (add ? e.Code is LdapRefused.AttributeExists or LdapRefused.EntryExists : e.Code is LdapRefused.NoSuchAttribute or LdapRefused.Unwilling)
        {
            return (false, null); // already in it, or already out
        }
        catch (LdapRefused e)
        {
            return (false, e);
        }
    }

    /// <summary>Adds to (or removes from) the groups. Returns what failed, or null. Each group must be in scope and not built-in. Done collects the groups changed.</summary>
    private static async Task<string?> Join(ILdap ldap, DirectoryToolsFile f, string userDn, IEnumerable<string> groups, bool add, CancellationToken stop, List<string>? done = null)
    {
        var problems = new List<string>();
        foreach (var g in Listed(groups))
        {
            try
            {
                var group = await ChangeableGroup(ldap, f, g, stop);
                var (changed, refused) = await SetMember(ldap, group.Dn, userDn, add, stop);
                if (refused is not null)
                {
                    problems.Add(refused.Code == LdapRefused.InsufficientRights ? $"the service account does not have permission to change {Ldap.Name(g)}" : $"{Ldap.Name(g)}: {refused.Message}");
                }
                else if (changed)
                {
                    done?.Add(group.Dn);
                }
            }
            catch (ToolProblem e)
            {
                problems.Add(e.Message.TrimEnd('.'));
            }
        }
        if (problems.Count == 0)
        {
            return null;
        }
        var text = string.Join("; ", problems);
        return (add ? "Could not add to all groups: " : "Could not remove from all groups: ") + text + ".";
    }

    // Every OU and container ADUC shows (no advanced-only system ones, nothing under System). Ones nothing can be created in are listed too, with why, so the tree matches ADUC.
    private static async Task<List<AdOu>> PlacesIn(ILdap ldap, string root, CancellationToken stop)
    {
        var rows = await ldap.Find(root, "(&(|(objectClass=organizationalUnit)(objectClass=container)(objectClass=builtinDomain))(!(showInAdvancedViewOnly=TRUE)))",
            true, ["ou", "cn", "objectClass"], Limit, stop);
        return [.. rows.Where(r => !r.Dn.EndsWith($",CN=System,{ldap.BaseDn}", StringComparison.OrdinalIgnoreCase))
            .Select(r => new AdOu(r.Dn, r.Text("ou") ?? r.Text("cn") ?? Ldap.Name(r.Dn), Ldap.Path(r.Dn, ldap.BaseDn), Fixed(r, ldap.BaseDn)))
            .OrderBy(p => p.Path, StringComparer.OrdinalIgnoreCase)];
    }

    private static string? Fixed(LdapRow r, string baseDn) =>
        r.Texts("objectClass").Contains("builtinDomain", StringComparer.OrdinalIgnoreCase) ? "Contains the default built-in groups. New objects cannot be created here."
        : r.Dn.Equals($"CN=ForeignSecurityPrincipals,{baseDn}", StringComparison.OrdinalIgnoreCase) ? "Holds security principals from trusted domains. New objects cannot be created here."
        : r.Dn.Equals($"OU=Domain Controllers,{baseDn}", StringComparison.OrdinalIgnoreCase) ? "Reserved for domain controllers."
        : null;

    /// <summary>The OU picked (which must be there), or the fallback when none is.</summary>
    private static async Task<string> Place(ILdap ldap, string? dn, string fallback, CancellationToken stop)
    {
        var wanted = Words.Blank(dn) ?? fallback;
        if (!Ldap.Under(wanted, ldap.BaseDn))
        {
            throw new ToolProblem("That location is not in this domain.");
        }
        var found = (await ldap.Find(wanted, "(objectClass=*)", false, ["distinguishedName"], 1, stop)).FirstOrDefault();
        return found?.Dn ?? throw new ToolProblem($"{Ldap.Path(wanted, ldap.BaseDn)} no longer exists in Active Directory.");
    }

    /// <summary>Like Place, for where something new is made: never Builtin, ForeignSecurityPrincipals or Domain Controllers.</summary>
    private static async Task<string> Into(ILdap ldap, string? dn, string fallback, CancellationToken stop)
    {
        var place = await Place(ldap, dn, fallback, stop);
        var row = (await ldap.Find(place, "(objectClass=*)", false, ["objectClass"], 1, stop)).FirstOrDefault();
        return row is not null && Fixed(row, ldap.BaseDn) is { } why ? throw new ToolProblem(why) : place;
    }

    private static AdUser Person(LdapRow r, string baseDn, string service)
    {
        var flags = r.Number("userAccountControl") ?? NormalAccount;
        var computed = r.Number("msDS-User-Account-Control-Computed");
        var sam = r.Text("sAMAccountName") ?? Ldap.Name(r.Dn);
        return new AdUser(sam, r.Text("displayName"), r.Text("userPrincipalName"), r.Text("mail"), r.Text("title"), r.Text("description"),
            r.Dn, Ldap.Path(Ldap.Parent(r.Dn), baseDn),
            Enabled: (flags & Disabled) == 0,
            Locked: computed is { } c ? (c & LockedOut) != 0 : (r.Number("lockoutTime") ?? 0) > 0,
            NeverExpires: (flags & DontExpire) != 0,
            MustChange: r.Number("pwdLastSet") == 0,
            Protected: r.Number("adminCount") == 1,
            Service: string.Equals(sam, service, StringComparison.OrdinalIgnoreCase),
            // krbtgt, Guest and the like, and the mailboxes Exchange makes for itself.
            System: r.Text("isCriticalSystemObject") == "TRUE" || sam.StartsWith('$') || sam.StartsWith("SM_", StringComparison.OrdinalIgnoreCase)
                || sam.StartsWith("HealthMailbox", StringComparison.OrdinalIgnoreCase),
            LastSignIn: FileTime(r.Number("lastLogonTimestamp")),
            PasswordSet: FileTime(r.Number("pwdLastSet")),
            Created: When(r.Text("whenCreated")),
            Groups: [.. r.Texts("memberOf").Select(g => new AdGroupRef(g, Ldap.Name(g))).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)],
            Department: r.Text("department"),
            Manager: r.Text("manager") is { } boss ? Ldap.Name(boss) : null,
            // Computed by AD from the domain or fine-grained policy. Not for accounts that never expire.
            PasswordExpires: (flags & DontExpire) == 0 ? FileTime(r.Number("msDS-UserPasswordExpiryTimeComputed")) : null,
            AccountExpires: FileTime(r.Number("accountExpires")),
            ManagerDn: r.Text("manager"),
            First: r.Text("givenName"), Last: r.Text("sn"), Office: r.Text("physicalDeliveryOfficeName"), Phone: r.Text("telephoneNumber"), Company: r.Text("company"),
            Sensitive: (flags & NotDelegated) != 0, Smartcard: (flags & SmartcardRequired) != 0, Reversible: (flags & ReversiblePassword) != 0,
            DesOnly: (flags & DesKeysOnly) != 0, NoPreauth: (flags & NoPreauthNeeded) != 0,
            More: new AdUserMore(r.Text("initials"), r.Text("mobile"), r.Text("ipPhone"), r.Text("facsimileTelephoneNumber"), r.Text("streetAddress"), r.Text("l"), r.Text("st"),
                r.Text("postalCode"), r.Text("co"), r.Text("employeeID"), r.Text("employeeNumber"), r.Text("employeeType"), r.Text("homeDirectory"), r.Text("homeDrive"),
                r.Text("profilePath"), r.Text("scriptPath"), r.Text("wWWHomePage"), r.Text("info"), When(r.Text("whenChanged")),
                (int?)r.Number("badPwdCount"), FileTime(r.Number("badPasswordTime")), (int?)r.Number("logonCount"), SidText(r.Bytes("objectSid")),
                NoPasswordNeeded: (flags & PasswordNotRequired) != 0, Delegation: (flags & TrustedForDelegation) != 0,
                // Other email addresses: the smtp ones besides the main one (SMTP:).
                Aliases: [.. r.Texts("proxyAddresses").Where(p => p.StartsWith("smtp:", StringComparison.Ordinal)).Select(p => p[5..]).Order(StringComparer.OrdinalIgnoreCase)],
                Custom: Enumerable.Range(1, 15).Select(i => (Key: i.ToString(CultureInfo.InvariantCulture), Value: r.Text($"extensionAttribute{i}")))
                    .Where(x => !string.IsNullOrEmpty(x.Value)).ToDictionary(x => x.Key, x => x.Value!)));
    }

    /// <summary>A SID in its usual written form (S-1-5-21-…), from the bytes Active Directory keeps; on Docker too.</summary>
    internal static string? SidText(byte[]? b)
    {
        if (b is not { Length: >= 8 } || b.Length < 8 + (b[1] * 4))
        {
            return null;
        }
        long authority = 0;
        for (var i = 2; i < 8; i++)
        {
            authority = (authority << 8) | b[i];
        }
        var text = new StringBuilder($"S-{b[0]}-{authority}");
        for (var i = 0; i < b[1]; i++)
        {
            text.Append('-').Append(BitConverter.ToUInt32(b, 8 + (i * 4)));
        }
        return text.ToString();
    }

    /// <summary>The Kerberos encryption types msDS-SupportedEncryptionTypes allows, in words; null when it isn't set.</summary>
    private static string? Encryption(long? bits) => bits is not { } b ? null : string.Join(", ",
        new (int Bit, string Name)[] { (0x10, "AES256"), (0x8, "AES128"), (0x4, "RC4"), (0x2, "DES-MD5"), (0x1, "DES-CRC") }.Where(x => (b & x.Bit) != 0).Select(x => x.Name)) is { Length: > 0 } s ? s : "None";

    private static AdGroup Group(LdapRow r, string baseDn)
    {
        var type = r.Number("groupType") ?? 0;
        var (members, more) = r.Many("member");
        return new AdGroup(r.Dn, r.Text("cn") ?? Ldap.Name(r.Dn), r.Text("description"), Ldap.Path(Ldap.Parent(r.Dn), baseDn),
            Scope: (type & 8) != 0 ? "Universal" : (type & 4) != 0 ? "Domain local" : "Global",
            Security: type < 0,
            Members: members,
            MoreMembers: more,
            Protected: r.Number("adminCount") == 1,
            System: r.Text("isCriticalSystemObject") == "TRUE" || (type & 1) != 0,
            Groups: MemberOf(r), Email: r.Text("mail"), Notes: r.Text("info"),
            Username: r.Text("sAMAccountName"), ManagedBy: r.Text("managedBy") is { } boss ? Ldap.Name(boss) : null,
            Created: When(r.Text("whenCreated")), Changed: When(r.Text("whenChanged")), Sid: SidText(r.Bytes("objectSid")));
    }

    /// <summary>The last part of its SID, which is what primaryGroupID holds. Null without an objectSid.</summary>
    private static long? Rid(LdapRow r) => r.Bytes("objectSid") is { Length: >= 12 } sid ? BitConverter.ToUInt32(sid, sid.Length - 4) : null;

    private static AdMember Member(LdapRow r, string baseDn)
    {
        var kind = KindOf(r) is var known and ("computer" or "group" or "user") ? known : "other";
        var sam = r.Text("sAMAccountName");
        var name = kind == "user" ? r.Text("displayName") ?? r.Text("cn") : r.Text("cn");
        return new AdMember(r.Dn, name ?? Ldap.Name(r.Dn), kind, kind == "computer" ? sam?.TrimEnd('$') : sam, Ldap.Path(Ldap.Parent(r.Dn), baseDn));
    }

    private static AdComputer Computer(LdapRow r, string baseDn)
    {
        var flags = r.Number("userAccountControl") ?? 0x1000;
        return new AdComputer(r.Text("cn") ?? Ldap.Name(r.Dn), r.Dn, Ldap.Path(Ldap.Parent(r.Dn), baseDn), r.Text("dNSHostName"), r.Text("operatingSystem"),
            r.Text("operatingSystemVersion"), r.Text("description"), Enabled: (flags & Disabled) == 0, Controller: (flags & 0x2000) != 0,
            LastSignIn: FileTime(r.Number("lastLogonTimestamp")),
            Created: When(r.Text("whenCreated")),
            Groups: MemberOf(r), Location: r.Text("location"),
            Username: r.Text("sAMAccountName"), ServicePack: r.Text("operatingSystemServicePack"), Changed: When(r.Text("whenChanged")),
            PasswordSet: FileTime(r.Number("pwdLastSet")), ManagedBy: r.Text("managedBy") is { } boss ? Ldap.Name(boss) : null,
            Spns: r.Texts("servicePrincipalName").Count(), Sid: SidText(r.Bytes("objectSid")),
            // Windows LAPS, or the older Microsoft LAPS: when the local admin password is changed next.
            LapsExpires: FileTime(r.Number("msLAPS-PasswordExpirationTime") ?? r.Number("ms-Mcs-AdmPwdExpirationTime")),
            Delegation: (flags & TrustedForDelegation) != 0, Encryption: Encryption(r.Number("msDS-SupportedEncryptionTypes")));
    }

    /// <summary>The groups it is directly in, by name.</summary>
    private static List<AdGroupRef> MemberOf(LdapRow r) =>
        [.. r.Texts("memberOf").Select(g => new AdGroupRef(g, Ldap.Name(g))).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The DN, when it's in this domain.</summary>
    private static string Inside(string dn, string baseDn) =>
        Ldap.Under(dn?.Trim() ?? "", baseDn) ? dn!.Trim() : throw new ToolProblem("The object is not in this domain.");

    private static DateTime? FileTime(long? value) => value is > 0 and < long.MaxValue ? DateTime.FromFileTimeUtc(value.Value) : null;

    /// <summary>What Active Directory's refusal means, in words.</summary>
    private static string Said(LdapRefused e, string account, bool password = false) => e.Code switch
    {
        LdapRefused.InsufficientRights => $"Access denied. {account} does not have permission to make this change. Admin accounts are protected by Active Directory; change them in Active Directory Users and Computers.",
        LdapRefused.ConstraintViolation or LdapRefused.Unwilling when password => "The password does not meet the domain's password policy (length, complexity or history). Try a longer password.",
        LdapRefused.NoSuchObject => "The object no longer exists in Active Directory.",
        LdapRefused.EntryExists => "An object with that name already exists.",
        _ => $"Active Directory returned an error: {e.Message}.",
    };

    /// <summary>Why a name can't be an account's username (sAMAccountName), or null when it can.</summary>
    public static string? BadName(string name) =>
        name.Length == 0 ? "Enter a username."
        : name.Length > 20 ? "Usernames can be up to 20 characters (the pre-Windows 2000 logon name)."
        // The Windows account rules, and Active Directory's own: no spaces, no dot at the end.
        : AccountOrder.BadName(name) is not null || name.EndsWith('.') || name.Contains(' ') ? "Usernames cannot contain spaces or \" / \\ [ ] : ; | = , + * ? < > @, or end with a period."
        : null;

    private static string? Clean(string? domain) => Words.Blank(domain)?.TrimEnd('.').ToLowerInvariant();

    private static string BaseOf(string domain) => string.Join(',', domain.Split('.').Select(p => $"DC={p}"));

    private static string ScopeName(string dn, string baseDn, string domain) =>
        string.Equals(dn, baseDn, StringComparison.OrdinalIgnoreCase) ? $"all of {domain}" : Ldap.Path(dn, baseDn);

    private static string NewUsersOf(DirectoryToolsFile f) =>
        f.NewUsers ?? (string.Equals(f.Scope, BaseOf(f.Domain!), StringComparison.OrdinalIgnoreCase) ? $"CN=Users,{f.Scope}" : f.Scope!);

    private static string NewGroupsOf(DirectoryToolsFile f) => f.NewGroups ?? NewUsersOf(f);

    private static string NewComputersOf(DirectoryToolsFile f) =>
        f.NewComputers ?? (string.Equals(f.Scope, BaseOf(f.Domain!), StringComparison.OrdinalIgnoreCase) ? $"CN=Computers,{f.Scope}" : f.Scope!);

    // Read from disk once, then kept: only Save and Disconnect change it. Nobody changes the object handed out.
    private DirectoryToolsFile Load()
    {
        lock (gate)
        {
            return loaded ??= File.Exists(file) ? JsonSerializer.Deserialize<DirectoryToolsFile>(File.ReadAllText(file), Json) ?? new() : new();
        }
    }

    private void Save(DirectoryToolsFile f, bool keepConnections = false)
    {
        lock (gate)
        {
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(f, Json));
            File.Move(temp, file, overwrite: true);
            loaded = f;
        }
        if (!keepConnections)
        {
            pool?.Flush(); // a new account or password: the connections signed in with the old one go
        }
    }
}

/// <summary>Small pool of bound LDAP connections so each request doesn't reconnect. One request per connection at a time (the managed client isn't thread-safe). Idle for 5 minutes = closed, a failed one is dropped, and a stale one is checked before reuse.</summary>
public sealed class LdapPool : IDisposable
{
    private const int Most = 4;
    private static readonly long Idle = (long) TimeSpan.FromMinutes(5).TotalMilliseconds;
    private static readonly long Life = (long) TimeSpan.FromMinutes(30).TotalMilliseconds;
    private static readonly long Trusted = (long) TimeSpan.FromSeconds(30).TotalMilliseconds;

    private readonly Func<CancellationToken, Task<ILdap>> open;
    private readonly Lock gate = new();
    private readonly List<Kept> kept = [];
    private readonly Timer sweep;
    private int generation;
    private bool disposed;

    private sealed record Kept(ILdap Ldap, long Opened, long Used, int Generation);

    public LdapPool(Func<CancellationToken, Task<ILdap>> open)
    {
        this.open = open;
        sweep = new Timer(_ => Close(TakeKept(k => Stale(k, Environment.TickCount64))), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>A connection for one request: one that's kept and still answers, else a new one. Dispose it to give it back.</summary>
    public async Task<ILdap> Take(CancellationToken stop)
    {
        while (true)
        {
            Kept? next = null;
            List<Kept> stale;
            lock (gate)
            {
                var now = Environment.TickCount64;
                stale = kept.Where(k => Stale(k, now)).ToList();
                kept.RemoveAll(stale.Contains);
                if (kept.Count > 0)
                {
                    next = kept[^1]; // the one used last is the likeliest to still be open
                    kept.RemoveAt(kept.Count - 1);
                }
            }
            Close(stale);
            if (next is null)
            {
                break;
            }
            try
            {
                if (Environment.TickCount64 - next.Used <= Trusted || await Alive(next.Ldap, stop))
                {
                    return new Lease(this, next.Ldap, next.Opened, next.Generation);
                }
            }
            catch
            {
                next.Ldap.Dispose();
                throw;
            }
            next.Ldap.Dispose(); // the domain controller dropped it: the next one, or a new sign-in
        }
        int current;
        lock (gate)
        {
            current = generation;
        }
        return new Lease(this, await open(stop), Environment.TickCount64, current);
    }

    /// <summary>Closes every kept connection, and those lent out as they come back: the account or its password changed.</summary>
    public void Flush()
    {
        List<Kept> all;
        lock (gate)
        {
            generation++;
            all = [.. kept];
            kept.Clear();
        }
        Close(all);
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
        }
        sweep.Dispose();
        Flush();
    }

    private void Return(ILdap ldap, long opened, int from, bool broken)
    {
        lock (gate)
        {
            if (!broken && !disposed && from == generation && kept.Count < Most)
            {
                kept.Add(new Kept(ldap, opened, Environment.TickCount64, from));
                return;
            }
        }
        ldap.Dispose();
    }

    private static bool Stale(Kept k, long now) => now - k.Used > Idle || now - k.Opened > Life;

    private List<Kept> TakeKept(Func<Kept, bool> which)
    {
        lock (gate)
        {
            var taken = kept.Where(which).ToList();
            kept.RemoveAll(taken.Contains);
            return taken;
        }
    }

    private static void Close(List<Kept> connections) => connections.ForEach(k => k.Ldap.Dispose());

    private static async Task<bool> Alive(ILdap ldap, CancellationToken stop)
    {
        try
        {
            return (await ldap.Find("", "(objectClass=*)", false, ["defaultNamingContext"], 1, stop)).Count > 0;
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            return false;
        }
    }

    /// <summary>A pooled connection on loan to one request. Any error except a refusal from the directory means it isn't returned to the pool.</summary>
    private sealed class Lease(LdapPool pool, ILdap ldap, long opened, int generation) : ILdap
    {
        private bool broken;
        private int returned;

        public string BaseDn => ldap.BaseDn;

        public bool Encrypted => ldap.Encrypted;

        public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) =>
            Watch(ldap.Find(root, filter, subtree, attributes, limit, stop));

        public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) => Watch(ldap.Add(dn, attributes, stop));

        public Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop) => Watch(ldap.Modify(dn, changes, stop));

        public Task Delete(string dn, CancellationToken stop) => Watch(ldap.Delete(dn, stop));

        public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop) => Watch(ldap.WriteDacl(dn, descriptor, stop));

        public Task Rename(string dn, string rdn, string parent, CancellationToken stop) => Watch(ldap.Rename(dn, rdn, parent, stop));

        public Task<List<LdapRow>> FindDeleted(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) =>
            Watch(ldap.FindDeleted(root, filter, subtree, attributes, limit, stop));

        public Task Restore(string dn, string newDn, CancellationToken stop) => Watch(ldap.Restore(dn, newDn, stop));

        public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) => Watch(ldap.ReadAll(dn, stop));

        public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) => Watch(ldap.FindChildren(dn, attributes, limit, stop));

        public Task<string?> WhoAmI(CancellationToken stop) => Watch(ldap.WhoAmI(stop));

        public void Dispose()
        {
            if (Interlocked.Exchange(ref returned, 1) == 0)
            {
                pool.Return(ldap, opened, generation, broken);
            }
        }

        private async Task<T> Watch<T>(Task<T> work)
        {
            try
            {
                return await work;
            }
            catch (Exception e) when (e is not LdapRefused)
            {
                broken = true;
                throw;
            }
        }

        private async Task Watch(Task work)
        {
            try
            {
                await work;
            }
            catch (Exception e) when (e is not LdapRefused)
            {
                broken = true;
                throw;
            }
        }
    }
}

/// <summary>AD read as the computer account until the service account is set up: reads pass, every write is refused.</summary>
public sealed class ReadOnlyLdap(ILdap inner, string why) : ILdap
{
    public string BaseDn => inner.BaseDn;
    public bool Encrypted => inner.Encrypted;

    public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) => inner.Find(root, filter, subtree, attributes, limit, stop);
    public Task<List<LdapRow>> FindDeleted(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) => inner.FindDeleted(root, filter, subtree, attributes, limit, stop);
    public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) => inner.ReadAll(dn, stop);
    public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) => inner.FindChildren(dn, attributes, limit, stop);
    public Task<string?> WhoAmI(CancellationToken stop) => inner.WhoAmI(stop);

    public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) => Refuse();
    public Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop) => Refuse();
    public Task Delete(string dn, CancellationToken stop) => Refuse();
    public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop) => Refuse();
    public Task Rename(string dn, string rdn, string parent, CancellationToken stop) => Refuse();
    public Task Restore(string dn, string newDn, CancellationToken stop) => Refuse();

    public void Dispose() => inner.Dispose();

    private Task Refuse() => throw new ToolProblem(why, StatusCodes.Status409Conflict);
}
