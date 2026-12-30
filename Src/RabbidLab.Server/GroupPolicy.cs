namespace RabbidLab.Server;

/// <summary>Status is AD's flags: 0 enabled, 1 user settings disabled, 2 computer settings disabled, 3 both</summary>
public sealed record GpoView(
    string Id,
    string Name,
    int Status,
    int ComputerVersion,
    int UserVersion,
    string? Wmi,
    DateTime? Created,
    DateTime? Changed,
    bool HasComputer,
    bool HasUser);

/// <summary>the domain or an OU, Links in link order (1 wins)</summary>
public sealed record GpoPlaceView(
    string Dn,
    string Name,
    string Path,
    bool Domain,
    bool Blocked,
    List<GpoLinkView> Links);

public sealed record GpoLinkView(string Gpo, int Order, bool Enabled, bool Enforced);

public sealed record WmiFilterView(
    string Id,
    string Name,
    string? Description,
    string Space,
    string Query,
    int Queries,
    string? Author,
    DateTime? Changed);

public sealed record GpoBackupView(string Id, string Gpo, string Name, DateTime At, string? By, string? Comment);

/// <summary>Gpmc is whether it's installed here. Without it there are no settings, delegation, new GPOs, deletes or backups</summary>
public sealed record GroupPolicyView(
    string Domain,
    string Account,
    bool Gpmc,
    List<GpoView> Gpos,
    List<GpoPlaceView> Places,
    List<WmiFilterView> Filters,
    List<GpoBackupView> Backups);

/// <summary>what the settings report says about one GPO</summary>
public sealed record GpoDetail(
    string Id,
    List<GpoSetting> Computer,
    List<GpoSetting> User,
    List<GpoTrustee> Who,
    string? Owner,
    int? SysvolComputer,
    int? SysvolUser);

public sealed record GpoSetting(string Area, string Name, string Value);

/// <summary>Access is apply, read, edit, full or custom</summary>
public sealed record GpoTrustee(string Name, string? Sid, string Access, bool Denied, bool Inherited);

/// <summary>Order is the place it moves to, 1 first</summary>
public sealed record GpoLinkChange(
    bool Add = false,
    bool Remove = false,
    bool? Enabled = null,
    bool? Enforced = null,
    int? Order = null);

/// <summary>a new one when there's no Id</summary>
public sealed record WmiFilterEdit(string? Id, string? Name, string? Description, string? Query, string? Space);

/// <summary>a domain admin for one change, when the service account isn't allowed. Never saved</summary>
public sealed record GpoLogin(string? Username, string? Password)
{
    public static readonly GpoLogin None = new(null, null);

    public bool Given => !string.IsNullOrWhiteSpace(Username);
}

/// <summary>the page asks for a domain admin when it gets this one, then tries again</summary>
public sealed class GpoNeedsLogin(string message) : Exception(message);

public interface IGroupPolicy
{
    Task<ClientDeployView> ClientDeploy(CancellationToken stop);

    /// <summary>gives back the GPO's ID</summary>
    Task<string> DeployClient(ClientInstaller installer, GpoLogin login, string by, CancellationToken stop);

    Task StopClientDeploy(GpoLogin login, CancellationToken stop);

    /// <summary>everything the Group Policy page lists</summary>
    Task<GroupPolicyView> GroupPolicy(CancellationToken stop);

    Task<GpoDetail> GpoDetail(string id, CancellationToken stop);

    /// <summary>the same HTML report GPMC saves</summary>
    Task<(string Html, string Name)> GpoReport(string id, CancellationToken stop);

    /// <summary>from is the GPO to copy, link is where it goes. Warning is why it couldn't be linked</summary>
    Task<(string Id, string? Warning)> NewGpo(string name, string? from, string? link, GpoLogin login, CancellationToken stop);

    Task RenameGpo(string id, string name, GpoLogin login, CancellationToken stop);

    Task SetGpoStatus(string id, bool computer, bool user, GpoLogin login, CancellationToken stop);

    /// <summary>no filter takes the one it has off. Gives back the name of the one it has now</summary>
    Task<string?> SetGpoWmi(string id, string? filter, GpoLogin login, CancellationToken stop);

    Task SetGpoApply(string id, string trustee, bool apply, GpoLogin login, CancellationToken stop);

    /// <summary>takes a backup first</summary>
    Task DeleteGpo(string id, GpoLogin login, string by, CancellationToken stop);

    Task<GpoBackupView> BackupGpo(string id, string? comment, GpoLogin login, string by, CancellationToken stop);

    /// <summary>Failed is the names of the ones that didn't work</summary>
    Task<(int Done, List<string> Failed)> BackupAll(string? comment, GpoLogin login, string by, CancellationToken stop);

    /// <summary>gives back the GPO's ID</summary>
    Task<string> RestoreGpo(string backup, GpoLogin login, string by, CancellationToken stop);

    Task Link(string gpo, string target, GpoLinkChange change, GpoLogin login, CancellationToken stop);

    Task SetBlocked(string target, bool blocked, GpoLogin login, CancellationToken stop);

    /// <summary>gives back the filter's ID</summary>
    Task<string> SaveWmiFilter(WmiFilterEdit edit, GpoLogin login, string by, CancellationToken stop);

    Task DeleteWmiFilter(string id, GpoLogin login, CancellationToken stop);

    /// <summary>for the activity log, its ID when it can't be read</summary>
    Task<string> GpoName(string id, CancellationToken stop);

    /// <summary>contoso.com/Lab/Computers</summary>
    string PlaceName(string dn);
}
