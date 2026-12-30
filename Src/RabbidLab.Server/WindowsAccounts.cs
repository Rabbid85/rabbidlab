using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>this computer's own Windows accounts</summary>
public interface IWindowsAccounts
{
    /// <summary>the account's name when the password is right and it's an administrator here, else null</summary>
    Task<string?> Administrator(string name, string password, CancellationToken stop);

    /// <summary>list or change them, with the same code the client uses</summary>
    Task<AccountAnswer> Do(AccountOrder order, CancellationToken stop);

    /// <summary>who's in Administrators and every local account, null when Windows won't say</summary>
    Task<(List<WindowsMember> Admins, List<WindowsAccount> Locals)?> ReadAdmins(CancellationToken stop);

    /// <summary>a signed-in administrator as the account is now, null when Windows won't say</summary>
    Task<WindowsAdminCheck?> Recheck(string name, CancellationToken stop);
}

/// <summary>PasswordSet is in UTC ticks</summary>
public sealed record WindowsAdminCheck(bool Found, bool Enabled, bool Admin, long? PasswordSet);

public sealed class WindowsAccounts : IWindowsAccounts
{
    // called something else in every language, the SID is always the same
    private const string AdministratorsSid = "S-1-5-32-544";

    public Task<string?> Administrator(string name, string password, CancellationToken stop)
    {
        if (name.Length == 0 || password.Length == 0)
        {
            return Task.FromResult<string?>(null);
        }

        return Task.Run(() => OperatingSystem.IsWindows() ? AdministratorName(name, password) : null, stop);
    }

    public Task<AccountAnswer> Do(AccountOrder order, CancellationToken stop)
    {
        var problem = $"{Product.Title} is not running on Windows here, so this server has no local Windows accounts.";
        return Task.Run(() => OperatingSystem.IsWindows() ? WindowsUsers.Do(order) : AccountAnswer.Failed(order.Id, problem), stop);
    }

    public Task<(List<WindowsMember> Admins, List<WindowsAccount> Locals)?> ReadAdmins(CancellationToken stop) =>
        Task.Run<(List<WindowsMember>, List<WindowsAccount>)?>(
            () =>
            {
                if (!OperatingSystem.IsWindows())
                {
                    return null;
                }

                try
                {
                    return (WindowsUsers.Admins(), WindowsUsers.Locals());
                }
                catch (Exception e) when (e is SystemException or PrincipalException)
                {
                    return null;
                }
            },
            stop);

    public Task<WindowsAdminCheck?> Recheck(string name, CancellationToken stop)
    {
        if (name.Length == 0)
        {
            return Task.FromResult<WindowsAdminCheck?>(null);
        }

        return Task.Run(() => OperatingSystem.IsWindows() ? Look(name) : null, stop);
    }

    [SupportedOSPlatform("windows")]
    private static WindowsAdminCheck? Look(string name)
    {
        try
        {
            using var computer = new PrincipalContext(ContextType.Machine);
            using var user = UserPrincipal.FindByIdentity(computer, IdentityType.SamAccountName, name);
            if (user is null)
            {
                return new WindowsAdminCheck(false, false, false, null);
            }

            return new WindowsAdminCheck(
                true,
                user.Enabled != false,
                IsAdministrator(computer, user),
                user.LastPasswordSet?.ToUniversalTime().Ticks);
        }
        catch (Exception e) when (e is PrincipalException or COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? AdministratorName(string name, string password)
    {
        try
        {
            using var computer = new PrincipalContext(ContextType.Machine);
            if (!computer.ValidateCredentials(name, password))
            {
                return null;
            }

            using var user = UserPrincipal.FindByIdentity(computer, IdentityType.SamAccountName, name);
            return user is not null && IsAdministrator(computer, user) ? user.SamAccountName : null;
        }
        catch (Exception e) when (e is PrincipalException or COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsAdministrator(PrincipalContext computer, UserPrincipal user)
    {
        using var administrators = GroupPrincipal.FindByIdentity(computer, IdentityType.Sid, AdministratorsSid);
        return administrators is not null && user.IsMemberOf(administrators);
    }
}
