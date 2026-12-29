using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools : IServiceAccount
{
    private const string InChain = "1.2.840.113556.1.4.1941"; // memberOf through groups in groups

    public static readonly TimeSpan PasswordLife = TimeSpan.FromDays(30);

    private ServiceHealth? health;

    public static string SignInFailedText => "Active Directory is read-only because the service account sign-in failed. Fix the service account in Settings, Active Directory.";

    public ServiceHealth? Health => health;

    private bool IsSignInFailing => health is { State: not "ok" };

    public async Task<SignInTest> TestSignIn(SetupForm form, CancellationToken stop)
    {
        var domain = PickDomain(form.Domain);
        var username = form.Username?.Trim() ?? "";
        using var ldap = await SignInAs(domain, username, form.Password ?? "", stop);
        var account = Ldap.Account(username);
        var user = await Ldap.Bound(ldap, username, ["sAMAccountName"], stop)
            ?? throw new ToolProblem($"{account} signed in, but the account was not found in {domain}.");
        var places = await ReadPlaces(ldap, ldap.BaseDn, stop);
        var ous = places.Count(place => place.Dn.StartsWith("OU=", StringComparison.OrdinalIgnoreCase));
        return new SignInTest(user.Text("sAMAccountName") ?? account, await IsDomainAdmin(ldap, user.Dn, stop), ous);
    }

    public async Task<ServiceHealth?> Check(CancellationToken stop)
    {
        var setup = Load();
        if (!IsConfigured(setup))
        {
            health = null;
            return null;
        }

        var before = health;
        ServiceHealth now;
        try
        {
            // not from the pool, those stay signed in after the account stopped working
            using var ldap = await TrySignInAsService(setup, stop);
            now = ldap is not null ? new ServiceHealth("ok", null, DateTime.UtcNow) : await FindWhySignInFails(setup, stop);
        }
        catch (DirectoryProblem)
        {
            // no domain controller answered, that's not the account's fault
            return before;
        }

        health = now;
        if ((before?.State ?? "ok") != now.State)
        {
            pool?.Flush();
        }

        return now;
    }

    public async Task<ServiceHealth> Repair(RepairForm form, CancellationToken stop)
    {
        var setup = Load();
        if (!IsConfigured(setup))
        {
            throw new ToolProblem("The Active Directory service account is not configured. Configure it first.", StatusCodes.Status409Conflict);
        }

        // it may be something else by now, or fine again
        var tested = await Check(stop);
        if (tested?.State == "ok")
        {
            return tested;
        }

        if (tested?.State == "rejected" && !setup.Made)
        {
            await TakeNewPassword(setup, form.AccountPassword ?? "", stop);
        }
        else
        {
            await RepairAs(setup, form, tested?.State, stop);
        }

        return (await Check(stop))!;
    }

    public async Task<DateTime> ChangePassword(CancellationToken stop)
    {
        var setup = Load();
        if (!setup.Rotates || !IsConfigured(setup))
        {
            throw new ToolProblem($"{Product.Title} does not manage this account's password.", StatusCodes.Status409Conflict);
        }

        if (secrets.TryDecrypt(setup.Password) is null)
        {
            throw new ToolProblem("The service account password could not be decrypted on this server. Repair the service account.", StatusCodes.Status409Conflict);
        }

        using var ldap = await TrySignInAsService(setup, stop)
            ?? throw new ToolProblem($"{setup.Domain} rejected the password for {setup.Account}. Repair the service account first.", StatusCodes.Status409Conflict);
        using var ad = new AdSession(ldap, setup, stop);
        var row = await FindServiceAccount(ad, "sAMAccountName")
            ?? throw new ToolProblem($"{setup.Account} was not found in {setup.Domain}.");
        try
        {
            return await SetServicePassword(ad, row) + PasswordLife;
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account, isPassword: true));
        }
    }

    public bool PasswordDue(DateTime now) =>
        Load() is { Rotates: true } setup && (setup.PasswordSet ?? setup.At ?? now) + PasswordLife <= now;

    // null when AD turns it down
    private async Task<ILdap?> TrySignInAsService(DirectoryToolsFile setup, CancellationToken stop)
    {
        if (secrets.TryDecrypt(setup.Password) is not { } password)
        {
            return null;
        }

        return await openAs(setup.Domain!, await FindHost(setup.Domain!, stop), $"{setup.Account}@{setup.Domain}", password, stop);
    }

    // AD only says no, so ask as this computer what's wrong with it
    private async Task<ServiceHealth> FindWhySignInFails(DirectoryToolsFile setup, CancellationToken stop)
    {
        var now = DateTime.UtcNow;
        var rejected = new ServiceHealth("rejected", $"{setup.Account} sign-in failed: the password was rejected by {setup.Domain}.", now);
        if (AsComputer is null)
        {
            return rejected;
        }

        try
        {
            using var ldap = await AsComputer(setup.Domain!, await FindHost(setup.Domain!, stop), stop);
            if (ldap is null)
            {
                return rejected;
            }

            var ad = new AdSession(ldap, setup, stop);
            var row = await FindServiceAccount(
                ad,
                "userAccountControl",
                "msDS-User-Account-Control-Computed",
                "lockoutTime",
                "accountExpires");
            if (row is null)
            {
                return rejected;
            }

            var isExpired = ReadFileTime(row.Number("accountExpires")) < now;
            if (isExpired || (AccountFlagsOf(row) & Disabled) != 0)
            {
                return new ServiceHealth("disabled", $"{setup.Account} is disabled or expired in Active Directory.", now);
            }

            return IsLocked(row)
                ? new ServiceHealth("locked", $"{setup.Account} is locked out in Active Directory after failed sign-ins.", now)
                : rejected;
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            return rejected;
        }
    }

    // not our account, so its owner changed the password and typed it here
    private async Task TakeNewPassword(DirectoryToolsFile setup, string password, CancellationToken stop)
    {
        using var ldap = await openAs(setup.Domain!, await FindHost(setup.Domain!, stop), $"{setup.Account}@{setup.Domain}", password, stop)
            ?? throw new ToolProblem($"{setup.Domain} rejected that password for {setup.Account}.");
        Save(setup.With(x => x.Password = secrets.Encrypt(password)));
    }

    private async Task RepairAs(DirectoryToolsFile setup, RepairForm form, string? state, CancellationToken stop)
    {
        var username = form.Username?.Trim() ?? "";
        using var ad = new AdSession(await SignInAs(setup.Domain!, username, form.Password ?? "", stop), setup, stop);
        var row = await FindServiceAccount(ad, "userAccountControl")
            ?? throw new ToolProblem($"{setup.Account} was not found in {setup.Domain}. Disconnect the service account, then set up a new one.");
        try
        {
            switch (state)
            {
                case "locked":
                    await ad.Connection.Modify(row.Dn, [new(LdapChange.Replace, "lockoutTime", "0")], stop);
                    break;
                case "disabled":
                    LdapMod neverExpires = new(LdapChange.Replace, "accountExpires", "0");
                    await ad.Connection.Modify(row.Dn, [SetAccountFlags(AccountFlagsOf(row) & ~Disabled), neverExpires], stop);
                    break;
                case "rejected":
                    await SetServicePassword(ad, row);
                    break;
            }
        }
        catch (LdapRefused e)
        {
            var signedIn = Ldap.Account(username);
            throw new ToolProblem(e.Code == LdapRefused.InsufficientRights
                ? $"Access denied. {signedIn} does not have permission to change {setup.Account}. Sign in as a domain admin."
                : Explain(e, signedIn, isPassword: state == "rejected"));
        }
    }

    private async Task<DateTime> SetServicePassword(AdSession ad, LdapRow row)
    {
        if (!ad.Connection.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }

        var password = Passwords.Make(64);
        await ad.Connection.Modify(row.Dn, [new(LdapChange.Replace, "unicodePwd", Ldap.Password(password))], ad.Stop);

        // save it right away, until then only AD knows it
        var now = DateTime.UtcNow;
        Save(ad.Setup.With(x =>
        {
            x.Password = secrets.Encrypt(password);
            x.PasswordSet = now;
        }));
        return now;
    }

    // the places people picked stay, as long as the new account reaches them
    private void SaveAccount(DirectoryToolsFile next)
    {
        var before = Load();
        var isSameDomain = string.Equals(before.Domain, next.Domain, StringComparison.OrdinalIgnoreCase);
        string? Keep(string? dn) => isSameDomain && dn is not null && Ldap.Under(dn, next.Scope!) ? dn : null;

        next.NewUsers = Keep(before.NewUsers);
        next.NewGroups = Keep(before.NewGroups);
        next.NewComputers = Keep(before.NewComputers);
        next.LeaverOu = Keep(before.LeaverOu);
        next.NewUserGroups = before.NewUserGroups?.Where(group => Keep(group) is not null).ToList();
        next.ArchiveShare = isSameDomain ? before.ArchiveShare : null;
        health = new ServiceHealth("ok", null, DateTime.UtcNow);
        Save(next);
    }

    private static Task<LdapRow?> FindServiceAccount(AdSession ad, params string[] attributes) =>
        ad.FindFirst($"(&(objectClass=user)(sAMAccountName={ActiveDirectory.Escape(ad.Account)}))", attributes);

    // by its number, the name is different in every language
    private static async Task<LdapRow> FindDomainAdmins(ILdap ldap, CancellationToken stop)
    {
        var domain = SidText((await ldap.Read(ldap.BaseDn, ["objectSid"], stop))?.Bytes("objectSid"));
        var group = domain is null ? null : await ldap.FindFirst($"(&(objectClass=group)(objectSid={domain}-512))", ["cn"], stop);
        return group ?? throw new ToolProblem("The Domain Admins group was not found.");
    }

    private static async Task<bool> IsDomainAdmin(ILdap ldap, string dn, CancellationToken stop)
    {
        var admins = await FindDomainAdmins(ldap, stop);
        var filter = $"(memberOf:{InChain}:={ActiveDirectory.Escape(admins.Dn)})";
        return (await ldap.Find(dn, filter, false, ["cn"], 1, stop)).Count > 0;
    }
}
