using System.DirectoryServices.AccountManagement;
using System.Runtime.Versioning;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>This computer's own Windows accounts: .\name sign-ins, as Windows validates them, and the user tools' changes.</summary>
public interface IWindowsAccounts
{
    /// <summary>Returns the account name if the password is right and it is in this computer's Administrators group, else null.</summary>
    Task<string?> Administrator(string name, string password, CancellationToken stop);

    /// <summary>Lists or changes this computer's accounts (WindowsUsers, the same code the client runs).</summary>
    Task<AccountAnswer> Do(AccountOrder order, CancellationToken stop);

    /// <summary>Members of this computer's Administrators group, and its local accounts without their groups. Null if Windows won't say.</summary>
    Task<(List<WindowsMember> Admins, List<WindowsAccount> Locals)?> ReadAdmins(CancellationToken stop);

    /// <summary>A signed-in administrator's account as it is now, for sessions that last; null when Windows won't say.</summary>
    Task<WindowsAdminCheck?> Recheck(string name, CancellationToken stop);
}

/// <summary>Whether the account still exists, is enabled and is in Administrators, and when its password was last set (UTC ticks).</summary>
public sealed record WindowsAdminCheck(bool Found, bool Enabled, bool Admin, long? PasswordSet);

public sealed class WindowsAccounts : IWindowsAccounts
{
    public Task<string?> Administrator(string name, string password, CancellationToken stop) =>
        name.Length == 0 || password.Length == 0 ? Task.FromResult<string?>(null)
        : Task.Run(() => OperatingSystem.IsWindows() ? Check(name, password) : null, stop);

    public Task<AccountAnswer> Do(AccountOrder order, CancellationToken stop) =>
        Task.Run(() => OperatingSystem.IsWindows() ? WindowsUsers.Do(order) : AccountAnswer.Failed(order.Id, $"{Product.Title} is not running on Windows here, so this server has no local Windows accounts."), stop);

    public Task<(List<WindowsMember> Admins, List<WindowsAccount> Locals)?> ReadAdmins(CancellationToken stop) => Task.Run<(List<WindowsMember>, List<WindowsAccount>)?>(() =>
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
    }, stop);

    public Task<WindowsAdminCheck?> Recheck(string name, CancellationToken stop) =>
        name.Length == 0 ? Task.FromResult<WindowsAdminCheck?>(null) : Task.Run(() => OperatingSystem.IsWindows() ? Read(name) : null, stop);

    [SupportedOSPlatform("windows")]
    private static WindowsAdminCheck? Read(string name)
    {
        try
        {
            using var machine = new PrincipalContext(ContextType.Machine);
            using var user = UserPrincipal.FindByIdentity(machine, IdentityType.SamAccountName, name);
            if (user is null)
            {
                return new WindowsAdminCheck(false, false, false, null);
            }
            using var admins = GroupPrincipal.FindByIdentity(machine, IdentityType.Sid, "S-1-5-32-544");
            return new WindowsAdminCheck(true, user.Enabled != false, admins is not null && user.IsMemberOf(admins), user.LastPasswordSet?.ToUniversalTime().Ticks);
        }
        catch (Exception e) when (e is PrincipalException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? Check(string name, string password)
    {
        try
        {
            using var machine = new PrincipalContext(ContextType.Machine);
            if (!machine.ValidateCredentials(name, password))
            {
                return null;
            }
            using var user = UserPrincipal.FindByIdentity(machine, IdentityType.SamAccountName, name);
            using var admins = GroupPrincipal.FindByIdentity(machine, IdentityType.Sid, "S-1-5-32-544"); // Administrators, in any language
            return user is not null && admins is not null && user.IsMemberOf(admins) ? user.SamAccountName : null;
        }
        catch (Exception e) when (e is PrincipalException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
