namespace RabbidLab.Server;

public sealed record AdSettingsForm(
    string? NewUsers,
    string? NewGroups = null,
    string? NewComputers = null,
    List<string>? NewUserGroups = null,
    string? LeaverOu = null,
    string? ArchiveShare = null);

public sealed record PasswordReset(string? Password, bool MustChange);

public sealed record OnForm(bool On);

public sealed record GroupsForm(List<string>? Add, List<string>? Remove);

public sealed record AdminsForm(List<string>? Add, List<string>? Remove);

public sealed record GroupMembersForm(string? Dn, List<string>? Add, List<string>? Remove);

public sealed record WindowsAccountForm(
    string? Name,
    string? FullName,
    string? Description,
    string? Password,
    bool MustChange,
    bool NeverExpires,
    List<string>? Groups);
