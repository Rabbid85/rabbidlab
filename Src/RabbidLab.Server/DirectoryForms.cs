namespace RabbidLab.Server;

/// <summary>what the setup page shows after the admin signed in</summary>
public sealed record SetupLook(
    string Domain,
    string BaseDn,
    List<AdOu> Places,
    string AccountOu,
    string Account);

/// <summary>Existing means the sign-in typed here is the account to keep, nothing gets made</summary>
public sealed record SetupForm(
    string? Domain,
    string? Username,
    string? Password,
    bool Existing,
    string? Account,
    string? Ou,
    string? Scope,
    string? Kind = null);

public sealed record ReadOnlyForm(bool On);

public sealed record NewAdUser(
    string? First,
    string? Last,
    string? Display,
    string? Username,
    string? Ou,
    string? Password,
    bool MustChange,
    bool Enabled,
    bool NeverExpires,
    string? Description,
    string? Email,
    string? Title,
    List<string>? Groups);

public sealed record NewAdGroup(
    string? Name,
    string? Scope,
    bool Security,
    string? Ou,
    string? Description);

/// <summary>made before the computer joins</summary>
public sealed record NewAdComputer(string? Name, string? Ou, string? Description);

/// <summary>In is the domain or the OU it goes in</summary>
public sealed record NewAdOu(string? Name, string? In);

/// <summary>null leaves a field alone, empty clears it</summary>
public sealed record UserEdit(
    string? First,
    string? Last,
    string? Display,
    string? Description,
    string? Office,
    string? Phone,
    string? Email,
    string? Title,
    string? Department,
    string? Company,
    string? Manager);

/// <summary>null leaves a field alone, empty clears it</summary>
public sealed record ObjectEdit(
    string? Dn,
    string? Description,
    string? Email,
    string? Notes,
    string? Location);

public sealed record FlagForm(string? Flag, bool On);

/// <summary>the last day it works as yyyy-MM-dd, empty for never</summary>
public sealed record ExpiryForm(string? Date);

public sealed record AdRenameForm(string? Name);

public sealed record AdMoveForm(string? Ou);

public sealed record ObjectMoveForm(string? Dn, string? Ou);

public sealed record ObjectGroupsForm(string? Dn, List<string>? Add, List<string>? Remove);
