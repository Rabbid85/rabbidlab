namespace RabbidLab.Server;

/// <summary>what the Group Policy editor calls the settings a report only gives an internal name for</summary>
internal static class GpoSettingNames
{
    public static readonly Dictionary<string, (string Name, string? Unit)> Accounts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MinimumPasswordLength"] = ("Minimum password length", "characters"),
        ["MaximumPasswordAge"] = ("Maximum password age", "days"),
        ["MinimumPasswordAge"] = ("Minimum password age", "days"),
        ["PasswordHistorySize"] = ("Enforce password history", "passwords remembered"),
        ["PasswordComplexity"] = ("Password must meet complexity requirements", null),
        ["ClearTextPassword"] = ("Store passwords using reversible encryption", null),
        ["LockoutBadCount"] = ("Account lockout threshold", "invalid sign-in attempts"),
        ["LockoutDuration"] = ("Account lockout duration", "minutes"),
        ["ResetLockoutCount"] = ("Reset account lockout counter after", "minutes"),
        ["AllowAdministratorLockout"] = ("Allow Administrator account lockout", null),
        ["MaxTicketAge"] = ("Maximum lifetime for user ticket", "hours"),
        ["MaxRenewAge"] = ("Maximum lifetime for user ticket renewal", "days"),
        ["MaxServiceAge"] = ("Maximum lifetime for service ticket", "minutes"),
        ["MaxClockSkew"] = ("Maximum tolerance for computer clock synchronization", "minutes"),
        ["TicketValidateClient"] = ("Enforce user logon restrictions", null),
    };

    public static readonly Dictionary<string, string> AccessPolicies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ForceLogoffWhenHourExpire"] = "Network security: Force logoff when logon hours expire",
        ["LSAAnonymousNameLookup"] = "Network access: Allow anonymous SID/Name translation",
        ["EnableAdminAccount"] = "Accounts: Administrator account status",
        ["EnableGuestAccount"] = "Accounts: Guest account status",
        ["NewAdministratorName"] = "Accounts: Rename administrator account",
        ["NewGuestName"] = "Accounts: Rename guest account",
    };

    public static readonly Dictionary<string, string> Rights = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SeInteractiveLogonRight"] = "Allow log on locally",
        ["SeDenyInteractiveLogonRight"] = "Deny log on locally",
        ["SeRemoteInteractiveLogonRight"] = "Allow log on through Remote Desktop Services",
        ["SeDenyRemoteInteractiveLogonRight"] = "Deny log on through Remote Desktop Services",
        ["SeNetworkLogonRight"] = "Access this computer from the network",
        ["SeDenyNetworkLogonRight"] = "Deny access to this computer from the network",
        ["SeBatchLogonRight"] = "Log on as a batch job",
        ["SeServiceLogonRight"] = "Log on as a service",
        ["SeBackupPrivilege"] = "Back up files and directories",
        ["SeRestorePrivilege"] = "Restore files and directories",
        ["SeShutdownPrivilege"] = "Shut down the system",
        ["SeRemoteShutdownPrivilege"] = "Force shutdown from a remote system",
        ["SeSystemtimePrivilege"] = "Change the system time",
        ["SeTimeZonePrivilege"] = "Change the time zone",
        ["SeDebugPrivilege"] = "Debug programs",
        ["SeTakeOwnershipPrivilege"] = "Take ownership of files or other objects",
        ["SeLoadDriverPrivilege"] = "Load and unload device drivers",
        ["SeSecurityPrivilege"] = "Manage auditing and security log",
        ["SeMachineAccountPrivilege"] = "Add workstations to domain",
        ["SeEnableDelegationPrivilege"] = "Enable computer and user accounts to be trusted for delegation",
        ["SeAssignPrimaryTokenPrivilege"] = "Replace a process level token",
        ["SeIncreaseQuotaPrivilege"] = "Adjust memory quotas for a process",
        ["SeAuditPrivilege"] = "Generate security audits",
        ["SeChangeNotifyPrivilege"] = "Bypass traverse checking",
        ["SeImpersonatePrivilege"] = "Impersonate a client after authentication",
        ["SeCreateGlobalPrivilege"] = "Create global objects",
        ["SeIncreaseBasePriorityPrivilege"] = "Increase scheduling priority",
        ["SeProfileSingleProcessPrivilege"] = "Profile single process",
        ["SeSystemProfilePrivilege"] = "Profile system performance",
        ["SeUndockPrivilege"] = "Remove computer from docking station",
        ["SeManageVolumePrivilege"] = "Perform volume maintenance tasks",
        ["SeIncreaseWorkingSetPrivilege"] = "Increase a process working set",
        ["SeCreatePagefilePrivilege"] = "Create a pagefile",
        ["SeSystemEnvironmentPrivilege"] = "Modify firmware environment values",
    };
}
