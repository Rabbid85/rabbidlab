using RabbidLab.Shared;
using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    public async Task<SetupLook> Look(string? domain, string username, string password, CancellationToken stop)
    {
        var name = PickDomain(domain);
        using var ldap = await SignInAs(name, username, password, stop);
        var places = await ReadPlaces(ldap, ldap.BaseDn, stop);
        var service = places.FirstOrDefault(place => place.Name.Equals("Service Accounts", StringComparison.OrdinalIgnoreCase));
        return new SetupLook(name, ldap.BaseDn, places, service?.Dn ?? $"CN=Users,{ldap.BaseDn}", "svc-rabbidlab");
    }

    public async Task<string?> Connect(SetupForm form, string by, CancellationToken stop)
    {
        var domain = PickDomain(form.Domain);
        var username = form.Username?.Trim() ?? "";
        if (!form.Existing && BadName(form.Account?.Trim() ?? "") is { } problem)
        {
            throw new ToolProblem(problem);
        }

        // whoever is signed in here, not our account, that one doesn't exist yet
        var admin = new DirectoryToolsFile
        {
            Domain = domain,
            Account = Ldap.Account(username),
            By = by,
        };
        using var ad = new AdSession(await SignInAs(domain, username, form.Password ?? "", stop), admin, stop);

        if (form.Existing)
        {
            return await KeepAccount(ad, form);
        }

        await MakeAccount(ad, form);
        return null;
    }

    public void Disconnect()
    {
        file.Delete();
        health = null;
        pool?.Flush();
    }

    /// <summary>why this can't be a username, null when it can</summary>
    public static string? BadName(string name)
    {
        if (name.Length == 0)
        {
            return "Enter a username.";
        }

        if (name.Length > 20)
        {
            return "Usernames can be up to 20 characters (the pre-Windows 2000 logon name).";
        }

        if (AccountOrder.BadName(name) is not null || name.EndsWith('.') || name.Contains(' '))
        {
            return "Usernames cannot contain spaces or \" / \\ [ ] : ; | = , + * ? < > @, or end with a period.";
        }

        return null;
    }

    private async Task<string?> KeepAccount(AdSession ad, SetupForm form)
    {
        var typed = form.Username?.Trim() ?? "";
        var user = await Ldap.Bound(ad.Connection, typed, ["sAMAccountName"], ad.Stop)
            ?? throw new ToolProblem($"{ad.Account} signed in, but the account was not found in {ad.Domain}.");
        var setup = new DirectoryToolsFile
        {
            Domain = ad.Domain,
            Account = user.Text("sAMAccountName") ?? ad.Account,
            Password = secrets.Encrypt(form.Password ?? ""),
            By = ad.Setup.By,
            At = DateTime.UtcNow,
        };

        if (form.Kind == "admin")
        {
            if (!await IsDomainAdmin(ad.Connection, user.Dn, ad.Stop))
            {
                throw new ToolProblem($"{setup.Account} is not a member of Domain Admins in {ad.Domain}. Enter a domain admin account, or select Delegated.");
            }

            // somebody else owns it, so we never touch its password
            SaveAccount(setup.With(x =>
            {
                x.Scope = ad.BaseDn;
                x.Kind = "admin";
            }));
            return null;
        }

        var scope = await FindPlace(ad, form.Scope, ad.BaseDn);
        var rights = await ad.Read(scope, "allowedChildClassesEffective");
        SaveAccount(setup.With(x => x.Scope = scope));

        var mayCreate = rights?.Texts("allowedChildClassesEffective").Contains("user", StringComparer.OrdinalIgnoreCase) == true;
        return mayCreate
            ? null
            : $"{setup.Account} does not have permission to create accounts in {ad.ScopeName(scope)}. Accounts can be listed, but creating them fails until that permission is delegated.";
    }

    private async Task MakeAccount(AdSession ad, SetupForm form)
    {
        var name = form.Account!.Trim();
        if (!ad.Connection.Encrypted)
        {
            throw new ToolProblem(NeedsLdaps);
        }

        if (await IsTaken(ad, name))
        {
            throw new ToolProblem($"An account named {name} already exists in {ad.Domain}. Enter a different name, or use an existing account.");
        }

        var isAdmin = form.Kind == "admin";
        var ou = await FindPlaceForNew(ad, form.Ou, $"CN=Users,{ad.BaseDn}");
        var scope = isAdmin ? ad.BaseDn : await FindPlace(ad, form.Scope, ad.BaseDn);
        var admins = isAdmin ? await FindDomainAdmins(ad.Connection, ad.Stop) : null;
        var dn = $"CN={Ldap.Escape(name)},{ou}";
        await AddServiceAccount(ad, dn, name, isAdmin);

        var password = Passwords.Make(64);
        try
        {
            await ad.Connection.Modify(dn, [new(LdapChange.Replace, "unicodePwd", Ldap.Password(password))], ad.Stop);
            await ad.Connection.Modify(dn, [SetAccountFlags(NormalAccount | DontExpire | NotDelegated)], ad.Stop);
            if (admins is not null)
            {
                await ad.Connection.Modify(admins.Dn, [new(LdapChange.Add, "member", dn)], ad.Stop);
            }
            else
            {
                await Delegate(ad, dn, scope);
            }

            var now = DateTime.UtcNow;
            SaveAccount(new DirectoryToolsFile
            {
                Domain = ad.Domain,
                Account = name,
                Password = secrets.Encrypt(password),
                Scope = scope,
                Made = true,
                By = ad.Setup.By,
                At = now,
                Kind = isAdmin ? "admin" : "delegated",
                Rotates = isAdmin,
                PasswordSet = now,
            });
        }
        catch (Exception e)
        {
            // someone closing the page lands here too
            await RemoveHalfMade(ad.Connection, dn);
            switch (e)
            {
                case LdapRefused { Code: LdapRefused.InsufficientRights } when isAdmin:
                    throw new ToolProblem($"Access denied. {ad.Account} cannot add {name} to Domain Admins. Sign in as a domain admin.");
                case LdapRefused { Code: LdapRefused.InsufficientRights }:
                    throw new ToolProblem($"Access denied. {ad.Account} cannot delegate permissions on {ad.ScopeName(scope)} to {name}. Sign in as a domain admin.");
                case LdapRefused refused:
                    throw new ToolProblem(Explain(refused, ad.Account));
                case FormatException:
                    throw new ToolProblem($"Could not change the permissions on {ad.ScopeName(scope)}: {e.Message}");
                default:
                    throw;
            }
        }
    }

    private static async Task AddServiceAccount(AdSession ad, string dn, string name, bool isAdmin)
    {
        var purpose = isAdmin ? "A domain admin: its password is changed by the server every 30 days." : "Manages users, groups and computers.";
        var attributes = new Dictionary<string, object[]>
        {
            ["objectClass"] = ["user"],
            ["sAMAccountName"] = [name],
            ["userPrincipalName"] = [$"{name}@{ad.Domain}"],
            ["displayName"] = [Product.Name],
            ["description"] = [$"{Product.Name} service account. {purpose} Created by {ad.Account} on {DateTime.UtcNow:yyyy-MM-dd}."],
            ["userAccountControl"] = [ToText(NormalAccount | Disabled)],
        };

        try
        {
            await ad.Connection.Add(dn, attributes, ad.Stop);
        }
        catch (LdapRefused e) when (e.Code == LdapRefused.InsufficientRights)
        {
            throw new ToolProblem($"Access denied. {ad.Account} does not have permission to create accounts in {ad.PathOf(Ldap.Parent(dn))}. Sign in as a domain admin.");
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(Explain(e, ad.Account));
        }
    }

    // gives the new account its rights on the scope, nothing more
    private static async Task Delegate(AdSession ad, string dn, string scope)
    {
        var sid = (await ad.Read(dn, "objectSid"))?.Bytes("objectSid")
            ?? throw new ToolProblem($"{Ldap.Name(dn)} was created, but its SID could not be read.");
        var dacl = await ad.Connection.ReadDacl(scope, ad.Stop)
            ?? throw new ToolProblem($"Access denied. {ad.Account} cannot read the permissions on {ad.ScopeName(scope)}. Sign in as a domain admin.");
        await ad.Connection.WriteDacl(scope, Dacl.Grant(dacl, Dacl.Delegation(sid)), ad.Stop);
    }
}
