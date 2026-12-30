using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace RabbidLab.Shared;

/// <summary>lists and changes the accounts of the computer it runs on. Needs administrator rights</summary>
#if NET
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif
public static partial class WindowsUsers
{
    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            using var machine = new PrincipalContext(ContextType.Machine);
            var answer = order.Action switch
            {
                AccountOrder.List => List(machine),
                AccountOrder.Create => Create(machine, order),
                AccountOrder.Admins => ChangeAdmins(order),
                _ => Change(machine, order),
            };
            answer.Id = order.Id;
            return answer;
        }
        catch (PasswordException)
        {
            return AccountAnswer.Failed(order.Id, $"The password does not meet the password policy on {Environment.MachineName}. Use a longer password with uppercase letters, numbers or symbols.");
        }
        catch (PrincipalExistsException)
        {
            return AccountAnswer.Failed(order.Id, $"An account named {order.Name?.Trim()} already exists on {Environment.MachineName}.");
        }
        catch (UnauthorizedAccessException)
        {
            return AccountAnswer.Failed(order.Id, $"Access denied on {Environment.MachineName}. This requires administrator rights, and the client is running as {Environment.UserName}.");
        }
        catch (Exception e) when (e is PrincipalException or COMException or InvalidOperationException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows error on {Environment.MachineName}: {MessageOf(e)}.");
        }
    }

    /// <summary>this computer's accounts. Their groups take much longer, so they're left out</summary>
    public static List<WindowsAccount> Locals()
    {
        using var machine = new PrincipalContext(ContextType.Machine);
        return Accounts(machine, withGroups: false);
    }

    private static AccountAnswer List(PrincipalContext machine) => new()
    {
        Ok = true,
        Accounts = Accounts(machine, withGroups: true),
        Groups = Groups(machine),
        Admins = AdminsOrNone(),
    };

    private static AccountAnswer Create(PrincipalContext machine, AccountOrder order)
    {
        if (AccountOrder.BadName(order.Name) is { } problem)
        {
            return AccountAnswer.Failed(null, problem);
        }

        if (string.IsNullOrEmpty(order.NewPassword))
        {
            return AccountAnswer.Failed(null, "Password is required.");
        }

        var name = order.Name!.Trim();
        using var user = new UserPrincipal(machine)
        {
            Name = name,
            DisplayName = Words.Blank(order.FullName),
            Description = Words.Blank(order.Description),
            Enabled = true,
            PasswordNeverExpires = order.NeverExpires && !order.MustChange,
        };
        user.SetPassword(order.NewPassword);
        user.Save();
        if (order.MustChange)
        {
            user.ExpirePasswordNow();
        }

        var notJoined = ChangeGroups(machine, user, order.Add, isAdding: true);
        return new AccountAnswer
        {
            Ok = true,
            Warning = notJoined is null ? null : $"Created {name}, but {notJoined}.",
        };
    }

    private static AccountAnswer Change(PrincipalContext machine, AccountOrder order)
    {
        var name = order.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return AccountAnswer.Failed(null, "Account name is required.");
        }

        using var user = UserPrincipal.FindByIdentity(machine, IdentityType.SamAccountName, name);
        if (user is null)
        {
            return AccountAnswer.Failed(null, $"Account {name} was not found on {Environment.MachineName}.");
        }

        return order.Action switch
        {
            AccountOrder.Password => SetPassword(user, order),
            AccountOrder.Enable => Enable(user, isEnabled: true),
            AccountOrder.Disable => Enable(user, isEnabled: false),
            AccountOrder.Groups => ChangeGroups(machine, user, order),
            AccountOrder.Delete => Delete(user),
            _ => AccountAnswer.Failed(null, $"This client version does not support the {order.Action} action."),
        };
    }

    private static AccountAnswer SetPassword(UserPrincipal user, AccountOrder order)
    {
        if (string.IsNullOrEmpty(order.NewPassword))
        {
            return AccountAnswer.Failed(null, "Password is required.");
        }

        user.SetPassword(order.NewPassword);
        if (user.IsAccountLockedOut())
        {
            user.UnlockAccount();
        }

        if (order.MustChange)
        {
            user.PasswordNeverExpires = false;
            user.Save();
            user.ExpirePasswordNow();
        }

        return new AccountAnswer { Ok = true };
    }

    private static AccountAnswer Enable(UserPrincipal user, bool isEnabled)
    {
        user.Enabled = isEnabled;
        user.Save();
        return new AccountAnswer { Ok = true };
    }

    private static AccountAnswer Delete(UserPrincipal user)
    {
        if (IsBuiltIn(user))
        {
            return AccountAnswer.Failed(null, $"{user.SamAccountName} is a built-in Windows account. Disable it instead.");
        }

        user.Delete();
        return new AccountAnswer { Ok = true };
    }

    private static AccountAnswer ChangeGroups(PrincipalContext machine, UserPrincipal user, AccountOrder order)
    {
        var problems = new[]
        {
            ChangeGroups(machine, user, order.Add, isAdding: true),
            ChangeGroups(machine, user, order.Remove, isAdding: false),
        };
        var sentences = problems
            .OfType<string>()
            .Select(problem => char.ToUpperInvariant(problem[0]) + problem.Substring(1) + ".")
            .ToList();
        return new AccountAnswer
        {
            Ok = true,
            Warning = sentences.Count == 0 ? null : string.Join(" ", sentences),
        };
    }

    // what went wrong, null when it all worked. One group that fails doesn't stop the others
    private static string? ChangeGroups(PrincipalContext machine, UserPrincipal user, List<string>? groups, bool isAdding)
    {
        var problems = new List<string>();
        foreach (var name in Names(groups))
        {
            try
            {
                using var group = GroupPrincipal.FindByIdentity(machine, name);
                if (group is null)
                {
                    problems.Add($"group {name} was not found");
                    continue;
                }

                ChangeMember(group, user, isAdding);
            }
            catch (Exception e) when (e is PrincipalException or COMException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {MessageOf(e)}");
            }
        }

        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    private static void ChangeMember(GroupPrincipal group, UserPrincipal user, bool isAdding)
    {
        try
        {
            if (group.Members.Contains(user) == isAdding)
            {
                return;
            }

            if (isAdding)
            {
                group.Members.Add(user);
            }
            else
            {
                group.Members.Remove(user);
            }

            group.Save();
        }
        catch (Exception e) when (e is PrincipalOperationException or NoMatchingPrincipalException or COMException)
        {
            // Contains goes over every member, and one deleted domain account in there makes it fail
            ChangeMemberBySid(group, user, isAdding);
        }
    }

    private static void ChangeMemberBySid(GroupPrincipal group, UserPrincipal user, bool isAdding)
    {
        const uint alreadyIn = 0x80070562;
        const uint alreadyOut = 0x80070561;
        var entry = (DirectoryEntry) group.GetUnderlyingObject();
        try
        {
            entry.Invoke(isAdding ? "Add" : "Remove", "WinNT://" + user.Sid.Value);
        }
        catch (Exception e) when (e is COMException or TargetInvocationException)
        {
            var cause = e.InnerException ?? e;
            var isSoAlready = cause is COMException && unchecked((uint) cause.HResult) == (isAdding ? alreadyIn : alreadyOut);
            if (!isSoAlready)
            {
                throw new PrincipalOperationException(cause.Message, cause);
            }
        }
    }

    private static List<WindowsAccount> Accounts(PrincipalContext machine, bool withGroups)
    {
        var found = new List<WindowsAccount>();
        using var everybody = new UserPrincipal(machine);
        using var search = new PrincipalSearcher(everybody);
        using var results = search.FindAll();
        foreach (var result in results)
        {
            using var user = (UserPrincipal) result;
            found.Add(new WindowsAccount
            {
                Name = user.SamAccountName ?? user.Name ?? "",
                FullName = Words.Blank(user.DisplayName),
                Description = Words.Blank(user.Description),
                Enabled = user.Enabled ?? true,
                Locked = IsLocked(user),
                NeverExpires = user.PasswordNeverExpires,
                BuiltIn = IsBuiltIn(user),
                Groups = withGroups ? GroupsOf(user) : null,
                LastSignIn = Utc(user.LastLogon),
                PasswordSet = PasswordSet(user),
            });
        }

        return found
            .OrderBy(account => account.BuiltIn)
            .ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> GroupsOf(UserPrincipal user)
    {
        var names = new List<string>();
        try
        {
            using var groups = user.GetGroups();
            foreach (var group in groups)
            {
                using (group)
                {
                    if (!string.IsNullOrEmpty(group.Name))
                    {
                        names.Add(group.Name);
                    }
                }
            }

            return names;
        }
        catch (PrincipalOperationException)
        {
            // half a list would look like all of it
            return new List<string>();
        }
    }

    // Administrators first
    private static List<WindowsGroup> Groups(PrincipalContext machine)
    {
        var found = new List<WindowsGroup>();
        using var every = new GroupPrincipal(machine);
        using var search = new PrincipalSearcher(every);
        using var results = search.FindAll();
        foreach (var result in results)
        {
            using var group = (GroupPrincipal) result;
            if (!string.IsNullOrEmpty(group.Name))
            {
                found.Add(new WindowsGroup
                {
                    Name = group.Name,
                    Sid = group.Sid?.Value,
                    Description = Words.Blank(group.Description),
                });
            }
        }

        return found
            .OrderBy(group => group.Sid != AdministratorsSid)
            .ThenBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // Administrator, Guest, DefaultAccount and WDAGUtilityAccount
    private static bool IsBuiltIn(UserPrincipal user)
    {
        var sid = user.Sid?.Value ?? "";
        return sid.Substring(sid.LastIndexOf('-') + 1) is "500" or "501" or "503" or "504";
    }

    private static bool IsLocked(UserPrincipal user)
    {
        try
        {
            return user.IsAccountLockedOut();
        }
        catch (Exception e) when (e is PrincipalException or COMException)
        {
            return false;
        }
    }

    // one that never had a password comes back as set this very second
    private static string? PasswordSet(UserPrincipal user)
    {
        var isNever = DateTime.UtcNow - user.LastPasswordSet?.ToUniversalTime() < TimeSpan.FromSeconds(1);
        return isNever ? null : Utc(user.LastPasswordSet);
    }

    // Windows gives local times here without saying so, and 1970 for never
    private static string? Utc(DateTime? time)
    {
        if (time is not { Year: > 1970 } known)
        {
            return null;
        }

        var local = known.Kind == DateTimeKind.Utc ? known : DateTime.SpecifyKind(known, DateTimeKind.Local);
        return local.ToUniversalTime().ToString("o");
    }

    // trimmed, without blanks or doubles
    private static IEnumerable<string> Names(List<string>? names) =>
        (names ?? new List<string>()).Select(Words.Blank).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    private static string MessageOf(Exception e) => e.Message.Trim().TrimEnd('.');
}
