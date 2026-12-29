using static RabbidLab.Server.AccountFlags;
using static RabbidLab.Server.DomainFilters;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    public async Task<(List<AdUser> Users, bool More)> Users(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var (rows, more) = await Search(ad, new AdQuery(ad.Scope, $"(&{People})", UserAttributes));
        var users = rows
            .Select(row => ToUser(ad, row))
            .OrderBy(user => user.Name ?? user.Username, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (users, more);
    }

    public async Task<AdUser> User(string username, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var row = await FindUser(ad, ad.Scope, username);
        CheckReach(row.Dn);
        return ToUser(ad, row);
    }

    public async Task<List<AccountToHelp>> ToHelp(int days, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        string[] attributes =
        [
            "sAMAccountName",
            "displayName",
            "userAccountControl",
            "msDS-User-Account-Control-Computed",
            "lockoutTime",
            "badPwdCount",
            "isCriticalSystemObject",
            "msDS-UserPasswordExpiryTimeComputed",
        ];

        var (locked, _) = await Search(ad, new AdQuery(ad.Scope, $"(&{People}{Enabled}(lockoutTime>=1))", attributes));
        var expiring = await FindExpiring(ad, attributes, days);

        var now = DateTime.UtcNow;
        bool IsSoon(DateTime? time) => time >= now.AddDays(-days) && time <= now.AddDays(days);

        var lockedOut = locked
            .Select(row => (User: ToUser(ad, row), Since: ReadFileTime(row.Number("lockoutTime"))))
            .Where(found => found.User is { Locked: true, Enabled: true, System: false })
            .Select(found => new AccountToHelp(found.User.Username, found.User.Name, true, found.Since, found.User.More?.BadPasswords));
        var runningOut = expiring
            .Select(row => ToUser(ad, row))
            .Where(user => user is { Enabled: true, System: false } && IsSoon(user.PasswordExpires))
            .Select(user => new AccountToHelp(user.Username, user.Name, false, user.PasswordExpires));
        return
        [
            .. lockedOut
                .Concat(runningOut)
                .DistinctBy(account => account.Username, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(account => account.Locked)
                .ThenBy(account => account.At),
        ];
    }

    public async Task<(AdUser User, string? Warning)> Create(NewAdUser form, string password, CancellationToken stop)
    {
        var username = form.Username?.Trim() ?? "";
        if (BadName(username) is { } problem)
        {
            throw new ToolProblem(problem);
        }

        CheckNotInRole(username, isGroup: false);
        var name = PlainText.Trimmed(form.Display) ?? PlainText.Trimmed($"{PlainText.Trimmed(form.First)} {PlainText.Trimmed(form.Last)}") ?? username;
        if (name.Length > 64)
        {
            throw new ToolProblem("Display names can be up to 64 characters.");
        }

        using var ad = await OpenSession(stop);
        if (!ad.Connection.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }

        var ou = await FindPlaceForNew(ad, form.Ou, NewUsersPlace(ad.Setup));
        CheckMayCreateIn(ad, ou, "users");
        CheckReach(ou);
        if (await IsTaken(ad, username))
        {
            throw new ToolProblem($"An account named {username} already exists in {ad.Domain}.");
        }

        var dn = $"CN={Ldap.Escape(name)},{ou}";
        await AddUser(ad, dn, username, form);
        try
        {
            await StartUsing(ad, dn, form, password);
        }
        catch (Exception e)
        {
            // or a disabled account without a password stays behind
            await RemoveHalfMade(ad.Connection, dn);
            if (e is LdapRefused refused)
            {
                throw new ToolProblem(Explain(refused, ad.Account, isPassword: true));
            }

            throw;
        }

        var (_, warning) = await AddToGroups(ad, dn, form.Groups ?? []);
        var row = await ad.Read(dn, UserAttributes) ?? throw new ToolProblem($"{username} was created, but could not be read back.");
        NoteCreate(row, "user", new ChangeStep("Account", ["None"], [$"{username} in {ad.PlaceName(ou)}"]));
        return (ToUser(ad, row), warning is null ? null : $"Created {username}, but {PlainText.LowerFirst(warning)}");
    }

    public async Task Delete(string username, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        await DeleteObject(ad, await FindUserToSwitch(ad, username), "user");
    }

    public async Task Password(string username, string password, bool mustChange, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        if (!ad.Connection.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }

        var user = await FindUserToSwitch(ad, username);
        List<LdapMod> changes =
        [
            new(LdapChange.Replace, "unicodePwd", Ldap.Password(password)),
            new(LdapChange.Replace, "lockoutTime", "0"),
        ];
        List<ChangeStep> steps = [new("Password", ["Not shown"], ["Not shown"])];
        if (mustChange)
        {
            changes.Add(new LdapMod(LdapChange.Replace, "pwdLastSet", "0"));
            if (user.Number("pwdLastSet") != 0)
            {
                steps.Add(new ChangeStep(AccountOptions.Get(AccountOptions.MustChange).Name, ["No"], ["Yes"]));
            }
        }

        await Modify(ad, user.Dn, [.. changes]);
        NoteNoUndo(ToChanged(user, "user"), "The previous password is not stored, so a password reset cannot be undone.", [.. steps]);
    }

    public async Task Unlock(string username, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var user = await FindChangeableUser(ad, username);
        await Modify(ad, user.Dn, new LdapMod(LdapChange.Replace, "lockoutTime", "0"));
        NoteNoUndo(
            ToChanged(user, "user"),
            "Active Directory locks an account only after too many incorrect passwords, so an unlock cannot be undone.",
            new ChangeStep("Locked out", [YesNo(IsLocked(user))], ["No"]));
    }

    public async Task Enable(string username, bool on, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        await SwitchAccount(ad, await FindUserToSwitch(ad, username), "user", on);
    }

    public async Task<string?> ChangeGroups(
        string username,
        IReadOnlyList<string> add,
        IReadOnlyList<string> remove,
        CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        return await ChangeGroupsOf(ad, await FindChangeableUser(ad, username), "user", add, remove);
    }

    // more people than AD sends at once, so only ask for passwords about as old as the domain allows
    private static async Task<List<LdapRow>> FindExpiring(AdSession ad, string[] attributes, int days)
    {
        const string DoesExpire = "(!(userAccountControl:1.2.840.113556.1.4.803:=65536))(pwdLastSet>=1)";
        var (rows, more) = await Search(ad, new AdQuery(ad.Scope, $"(&{People}{Enabled}{DoesExpire})", attributes));
        if (!more)
        {
            return rows;
        }

        // negative, in 100 nanosecond steps, and the lowest number means never
        var maxAge = (await ad.Read(ad.BaseDn, "maxPwdAge"))?.Number("maxPwdAge");
        if (maxAge is not (< 0 and > long.MinValue))
        {
            return rows;
        }

        string SetAt(int day) => ToText(DateTime.UtcNow.AddDays(day).ToFileTimeUtc() + maxAge.Value);
        var filter = $"(&{People}{Enabled}{DoesExpire}(pwdLastSet>={SetAt(-days)})(pwdLastSet<={SetAt(days)}))";
        return (await Search(ad, new AdQuery(ad.Scope, filter, attributes))).Rows;
    }

    private static async Task AddUser(AdSession ad, string dn, string username, NewAdUser form)
    {
        var name = Ldap.Name(dn);
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["user"],
            ["sAMAccountName"] = [username],
            ["userPrincipalName"] = [$"{username}@{ad.Domain}"],
            ["displayName"] = [name],
            ["userAccountControl"] = [ToText(NormalAccount | Disabled)],
        };
        AddFilled(attributes, "givenName", form.First);
        AddFilled(attributes, "sn", form.Last);
        AddFilled(attributes, "description", form.Description);
        AddFilled(attributes, "mail", form.Email);
        AddFilled(attributes, "title", form.Title);

        try
        {
            await ad.Connection.Add(dn, attributes, ad.Stop);
        }
        catch (LdapRefused e) when (e.Code == LdapRefused.EntryExists)
        {
            throw new ToolProblem($"An object named {name} already exists in {ad.PathOf(Ldap.Parent(dn))}. Enter a different display name.");
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account));
        }
    }

    // AD won't enable an account before it has a password
    private static async Task StartUsing(AdSession ad, string dn, NewAdUser form, string password)
    {
        await ad.Connection.Modify(dn, [new(LdapChange.Replace, "unicodePwd", Ldap.Password(password))], ad.Stop);

        var flags = NormalAccount;
        if (!form.Enabled)
        {
            flags |= Disabled;
        }

        if (form.NeverExpires)
        {
            flags |= DontExpire;
        }

        List<LdapMod> changes = [SetAccountFlags(flags)];
        if (form.MustChange && !form.NeverExpires)
        {
            changes.Add(new LdapMod(LdapChange.Replace, "pwdLastSet", "0"));
        }

        await ad.Connection.Modify(dn, changes, ad.Stop);
    }

    private static void AddFilled(Dictionary<string, object[]> attributes, string name, string? value)
    {
        if (PlainText.Trimmed(value) is { } text)
        {
            attributes[name] = [text];
        }
    }
}
