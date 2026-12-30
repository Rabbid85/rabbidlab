namespace RabbidLab.Server;

/// <summary>Group Policy changes run as the service account, or as a domain admin when it isn't allowed</summary>
public sealed partial class DirectoryTools
{
    private const string ReadOnlyNeedsAdmin =
        "Active Directory is read-only until the service account is configured. Sign in as a domain admin to make this change.";

    private const string NoGpmcHere =
        "Group Policy Management is not installed on this server. On Windows 10 or 11, run this in an elevated PowerShell: "
        + "Add-WindowsCapability -Online -Name Rsat.GroupPolicy.Management.Tools~~~~0.0.1.0. On Windows Server, run: Install-WindowsFeature GPMC.";

    private async Task<T> Change<T>(GpoLogin login, Func<ILdap, DirectoryToolsFile, Task<T>> work, CancellationToken stop)
    {
        var setup = GetSetup();
        if (setup.ReadOnly && !login.Given)
        {
            throw new GpoNeedsLogin(ReadOnlyNeedsAdmin);
        }

        using var ldap = login.Given ? await SignInAsAdmin(setup, login, stop) : await Open(stop);
        try
        {
            return await work(ldap, setup);
        }
        catch (LdapRefused e) when (e.Code == LdapRefused.InsufficientRights)
        {
            throw GpoDenied(setup, login);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem($"Active Directory returned an error: {e.Message}");
        }
    }

    private Task Change(GpoLogin login, Func<ILdap, DirectoryToolsFile, Task> work, CancellationToken stop) =>
        Change(
            login,
            async (ldap, setup) =>
            {
                await work(ldap, setup);
                return true;
            },
            stop);

    private async Task<T> RunGpmc<T>(
        GpoLogin login,
        Func<GpmcTarget, Task<T>> work,
        CancellationToken stop,
        bool readsOnly = false)
    {
        var setup = GetSetup();
        if (!Gpmc.Here)
        {
            throw new ToolProblem(NoGpmcHere, StatusCodes.Status501NotImplemented);
        }

        var (username, password) = await GpmcAccount(setup, login, readsOnly, stop);
        var target = new GpmcTarget(setup.Domain!, await FindHost(setup.Domain!, stop), username, password);
        try
        {
            return await work(target);
        }
        catch (GpmcDenied)
        {
            throw GpoDenied(setup, login);
        }
    }

    private Task RunGpmc(GpoLogin login, Func<GpmcTarget, Task> work, CancellationToken stop) =>
        RunGpmc(
            login,
            async target =>
            {
                await work(target);
                return true;
            },
            stop);

    private async Task<(string Username, string Password)> GpmcAccount(
        DirectoryToolsFile setup,
        GpoLogin login,
        bool readsOnly,
        CancellationToken stop)
    {
        if (login.Given)
        {
            // Windows only tries a login once it's used, so check it first
            using var signedIn = await SignInAsAdmin(setup, login, stop);
            var typed = login.Username!.Trim();
            var hasDomain = typed.Contains('\\') || typed.Contains('@');
            return (hasDomain ? typed : $"{typed}@{setup.Domain}", login.Password ?? "");
        }

        if (setup.ReadOnly)
        {
            // no username is this computer, enough for the reports
            return readsOnly ? ("", "") : throw new GpoNeedsLogin(ReadOnlyNeedsAdmin);
        }

        var password = secrets.TryDecrypt(setup.Password)
            ?? throw new ToolProblem(
                "The service account password could not be decrypted on this server. Configure the service account again.",
                StatusCodes.Status409Conflict);
        return ($"{setup.Account}@{setup.Domain}", password);
    }

    private async Task<ILdap> SignInAsAdmin(DirectoryToolsFile setup, GpoLogin login, CancellationToken stop)
    {
        try
        {
            return await openAs(setup.Domain!, await FindHost(setup.Domain!, stop), login.Username!.Trim(), login.Password ?? "", stop)
                ?? throw new GpoNeedsLogin("The username or password is incorrect.");
        }
        catch (DirectoryProblem e)
        {
            throw new ToolProblem(e.Message, StatusCodes.Status503ServiceUnavailable);
        }
    }

    // someone who signed in and still isn't allowed doesn't get asked again
    private static Exception GpoDenied(DirectoryToolsFile setup, GpoLogin login) => login.Given
        ? new ToolProblem($"Access denied. {Ldap.Account(login.Username!)} does not have permission. This requires a Domain Admin, or permissions delegated in Group Policy Management.")
        : new GpoNeedsLogin($"Access denied. {setup.Account} does not have permission to change Group Policy. Sign in as a domain admin to make this change.");
}
