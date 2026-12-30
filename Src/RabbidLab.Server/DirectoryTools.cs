using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

/// <summary>everything we do in AD, signed in as our own service account</summary>
public sealed partial class DirectoryTools(
    DataFolder folder,
    SettingsStore secrets,
    Accounts accounts,
    IDomainFinder finder,
    LdapOpener? opener = null) : IDirectoryTools, IDirectoryExtras, IDisposable
{
    private const int Limit = Ldap.PageSize;
    private const string NeedsLdaps = "Active Directory sets passwords only over an encrypted connection (LDAPS or StartTLS), and this connection is not encrypted. In Docker, install a certificate on the domain controllers that this computer trusts.";

    private readonly JsonFile<DirectoryToolsFile> file = folder.Json<DirectoryToolsFile>("directory-tools.json", JsonStyle.Indented);
    private readonly JsonFile<DirectoryReadOnlyFile> readOnly =
        folder.Json<DirectoryReadOnlyFile>("directory-read-only.json", JsonStyle.Indented);
    private readonly LdapOpener openAs = opener ?? Ldap.Open;
    private readonly Lock poolGate = new();
    private LdapPool? pool;

    public static string OnlyAdminsText => "The Active Directory service account is not configured. An admin with permission to configure it must set it up first.";

    public static string ReadOnlyText => "Active Directory is read-only until the service account is configured. Configure the service account to make changes.";

    public string? Domain => accounts.Directory?.Domain ?? ActiveDirectory.ThisDomain();

    /// <summary>reads AD as the computer account, null in Docker and anywhere else that can't</summary>
    public Func<string, string, CancellationToken, Task<ILdap?>>? AsComputer { get; set; } =
        opener is null && OperatingSystem.IsWindows() && !Product.InContainer ? Ldap.OpenAnonymous : null;

    /// <summary>the domain this computer is in, tests set their own</summary>
    public Func<string?> ComputerDomain { get; set; } = ActiveDirectory.ThisDomain;

    public bool CanReadHere => AsComputer is not null && ComputerDomain() is { Length: > 0 };

    public static ToolProblem NotConfigured() =>
        new("The Active Directory service account is not configured. Configure it first.", StatusCodes.Status409Conflict);

    public DirectoryToolsState? State()
    {
        var setup = Load();
        return IsConfigured(setup) ? ToState(setup) : null;
    }

    public DirectoryToolsState? Reading() => State() is null && ReadOnlySetup() is { } setup ? ToState(setup) : null;

    public void ReadHere(bool on, string by)
    {
        readOnly.Save(new DirectoryReadOnlyFile { On = on, By = by, At = DateTime.UtcNow });
        pool?.Flush();
    }

    public void Dispose() => pool?.Dispose();

    internal static string ScopeName(string dn, string baseDn, string domain) =>
        string.Equals(dn, baseDn, StringComparison.OrdinalIgnoreCase) ? $"all of {domain}" : Ldap.Path(dn, baseDn);

    private DirectoryToolsState ToState(DirectoryToolsFile setup)
    {
        var domain = setup.Domain!;
        var baseDn = BaseDnOf(domain);
        var newUsers = NewUsersPlace(setup);
        var newGroups = NewGroupsPlace(setup);
        var newComputers = NewComputersPlace(setup);

        // still set up, we just read as this computer until its sign-in works again
        var failing = !setup.ReadOnly && IsSignInFailing ? health : null;

        return new DirectoryToolsState(
            Domain: domain,
            Account: setup.Account!,
            Scope: setup.Scope!,
            ScopeName: ScopeName(setup.Scope!, baseDn, domain),
            NewUsers: newUsers,
            NewUsersName: ScopeName(newUsers, baseDn, domain),
            Made: setup.Made,
            By: setup.By,
            At: setup.At,
            NewGroups: newGroups,
            NewGroupsName: ScopeName(newGroups, baseDn, domain),
            NewComputers: newComputers,
            NewComputersName: ScopeName(newComputers, baseDn, domain),
            ReadOnly: setup.ReadOnly || failing is not null,
            Kind: setup.Kind ?? (setup.Made ? "delegated" : "existing"),
            Rotates: setup.Rotates,
            PasswordSet: setup.PasswordSet,
            PasswordNext: setup.Rotates ? (setup.PasswordSet ?? setup.At) + PasswordLife : null,
            Problem: failing?.State,
            ProblemText: failing?.Text,
            Tested: setup.ReadOnly ? null : health?.At,
            NewUserGroups: [.. (setup.NewUserGroups ?? []).Select(ToGroupRef)],
            LeaverOu: setup.LeaverOu ?? "",
            LeaverOuName: setup.LeaverOu is { } leavers ? ScopeName(leavers, baseDn, domain) : "",
            ArchiveShare: setup.ArchiveShare ?? "");
    }

    private DirectoryToolsFile Load() => file.Read();

    private void Save(DirectoryToolsFile setup, bool keepConnections = false)
    {
        file.Save(setup);

        // these are still signed in with the old account or password
        if (!keepConnections)
        {
            pool?.Flush();
        }
    }

    private static bool IsConfigured(DirectoryToolsFile setup) =>
        setup.Account is not null && setup.Domain is not null && setup.Scope is not null;

    // the whole domain, as this computer
    private DirectoryToolsFile? ReadOnlySetup()
    {
        if (AsComputer is null || ComputerDomain() is not { Length: > 0 } domain || !readOnly.Read().On)
        {
            return null;
        }

        return new DirectoryToolsFile
        {
            Domain = domain,
            Account = Environment.MachineName.ToUpperInvariant() + "$",
            Scope = BaseDnOf(domain),
            ReadOnly = true,
        };
    }

    private DirectoryToolsFile GetSetup()
    {
        var setup = Load();
        if (IsConfigured(setup))
        {
            return IsSignInFailing && AsComputer is not null ? setup.With(x => x.ReadOnly = true) : setup;
        }

        var reading = ReadOnlySetup()
            ?? throw NotConfigured();
        return MayReadBeforeSetup() ? reading : throw new ToolProblem(OnlyAdminsText, StatusCodes.Status403Forbidden);
    }

    private static bool MayReadBeforeSetup()
    {
        if (Caller.Current is not { } caller)
        {
            return false;
        }

        var allowed = caller.Roles.Allowed(caller.Who);
        return allowed.Contains(Permissions.AdConnect) || allowed.Contains(Permissions.AdReadOnly);
    }

    private async Task<AdSession> OpenSession(CancellationToken stop)
    {
        var connection = await Open(stop);
        try
        {
            return new AdSession(connection, GetSetup(), stop);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    // disposing it puts it back in the pool
    private Task<ILdap> Open(CancellationToken stop)
    {
        lock (poolGate)
        {
            pool ??= new LdapPool(SignIn);
        }

        return pool.Take(stop);
    }

    private async Task<ILdap> SignIn(CancellationToken stop)
    {
        var setup = GetSetup();
        try
        {
            return setup.ReadOnly ? await SignInAsComputer(setup, stop) : await SignInAsService(setup, stop);
        }
        catch (DirectoryProblem e)
        {
            throw new ToolProblem(e.Message, StatusCodes.Status503ServiceUnavailable);
        }
    }

    private async Task<ILdap> SignInAsComputer(DirectoryToolsFile setup, CancellationToken stop)
    {
        var domain = setup.Domain!;
        var connection = await AsComputer!(domain, await FindHost(domain, stop), stop)
            ?? throw new ToolProblem($"{Environment.MachineName} could not read {domain} with its computer account.", StatusCodes.Status409Conflict);
        return new ReadOnlyLdap(connection, IsSignInFailing ? SignInFailedText : ReadOnlyText);
    }

    private async Task<ILdap> SignInAsService(DirectoryToolsFile setup, CancellationToken stop)
    {
        var domain = setup.Domain!;
        var password = secrets.TryDecrypt(setup.Password)
            ?? throw new ToolProblem("The service account password could not be decrypted on this server. Configure the service account again.", StatusCodes.Status409Conflict);
        return await openAs(domain, await FindHost(domain, stop), $"{setup.Account}@{domain}", password, stop)
            ?? throw new ToolProblem($"{domain} rejected the password for {setup.Account}. The password may have changed or the account may be disabled. Configure the service account again.", StatusCodes.Status409Conflict);
    }

    // with what someone just typed, never kept
    private async Task<ILdap> SignInAs(string domain, string username, string password, CancellationToken stop) =>
        await openAs(domain, await FindHost(domain, stop), username, password, stop)
        ?? throw new ToolProblem("The username or password is incorrect.");

    // the domain controller picked for signing in, or whichever answers first
    private Task<string> FindHost(string domain, CancellationToken stop) =>
        finder.Host(domain, accounts.Directory is { } directory && directory.Domain == domain ? directory.Server : null, stop);

    private string PickDomain(string? typed) =>
        PlainText.Trimmed(typed)?.TrimEnd('.').ToLowerInvariant()
        ?? Domain
        ?? throw new ToolProblem("Enter the domain name, for example contoso.com.");

    private static string BaseDnOf(string domain) => string.Join(',', domain.Split('.').Select(part => $"DC={part}"));

    private static string Explain(LdapRefused e, string account, bool isPassword = false) => e.Code switch
    {
        LdapRefused.InsufficientRights => $"Access denied. {account} does not have permission to make this change. Admin accounts are protected by Active Directory; change them in Active Directory Users and Computers.",
        LdapRefused.ConstraintViolation or LdapRefused.Unwilling when isPassword => "The password does not meet the domain's password policy (length, complexity or history). Try a longer password.",
        LdapRefused.NoSuchObject => "The object no longer exists in Active Directory.",
        LdapRefused.EntryExists => "An object with that name already exists.",
        _ => $"Active Directory returned an error: {e.Message}.",
    };

    private static async Task Modify(AdSession ad, string dn, params LdapMod[] changes)
    {
        try
        {
            await ad.Connection.Modify(dn, changes, ad.Stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account, changes.Any(change => change.Attribute == "unicodePwd")));
        }
    }

    private static async Task DeleteObject(AdSession ad, LdapRow row, string kind)
    {
        await NoteDelete(ad, row, kind);
        try
        {
            await ad.Connection.Delete(row.Dn, ad.Stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account));
        }
    }

    // when making something failed halfway
    private static async Task RemoveHalfMade(ILdap ldap, string dn)
    {
        try
        {
            await ldap.Delete(dn, CancellationToken.None);
        }
        catch (Exception e) when (e is LdapRefused or DirectoryProblem or ToolProblem)
        {
            // it stays disabled then, the first problem is the one to show
        }
    }

    private static LdapMod SetAccountFlags(long flags) => new(LdapChange.Replace, "userAccountControl", ToText(flags));

    private static async Task SwitchAccount(AdSession ad, LdapRow row, string kind, bool isOn)
    {
        var before = AccountFlagsOf(row, kind);
        var after = isOn ? before & ~Disabled : before | Disabled;
        await Modify(ad, row.Dn, SetAccountFlags(after));
        NoteBit(row, kind, new FlagChange("Account", Disabled, before, after));
    }
}
