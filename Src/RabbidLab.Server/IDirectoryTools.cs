namespace RabbidLab.Server;

public interface IDirectoryTools
{
    /// <summary>the one people sign in with, or the one this computer is in</summary>
    string? Domain { get; }

    /// <summary>null until an account is set up</summary>
    DirectoryToolsState? State();

    /// <summary>same thing while we only read as this computer, null when we can't</summary>
    DirectoryToolsState? Reading();

    bool CanReadHere { get; }

    /// <summary>counts for the whole server, not just whoever clicked it</summary>
    void ReadHere(bool on, string by);

    Task<SetupLook> Look(string? domain, string username, string password, CancellationToken stop);

    /// <summary>gives back a warning when it works but not all the way</summary>
    Task<string?> Connect(SetupForm form, string by, CancellationToken stop);

    void Disconnect();

    /// <summary>kind is users, groups, computers or leavers, only leavers can be empty</summary>
    Task SetNewPlace(string kind, string dn, CancellationToken stop);

    Task SetNewUserGroups(IReadOnlyList<string> groups, CancellationToken stop);

    void SetArchiveShare(string share);

    Task<List<AdOu>> Places(CancellationToken stop);

    /// <summary>More means AD had more than it sent, same for the lists below</summary>
    Task<(List<AdUser> Users, bool More)> Users(CancellationToken stop);

    Task<AdUser> User(string username, CancellationToken stop);

    /// <summary>locked out, or with a password that just ran out or is about to</summary>
    Task<List<AccountToHelp>> ToHelp(int days, CancellationToken stop);

    /// <summary>the warning says which groups didn't work out</summary>
    Task<(AdUser User, string? Warning)> Create(NewAdUser form, string password, CancellationToken stop);

    Task Password(string username, string password, bool mustChange, CancellationToken stop);

    Task Unlock(string username, CancellationToken stop);

    Task Enable(string username, bool on, CancellationToken stop);

    Task<string?> ChangeGroups(string username, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop);

    Task Delete(string username, CancellationToken stop);

    Task<(List<AdGroup> Groups, bool More)> Groups(string? search, CancellationToken stop);

    /// <summary>direct members only, with the ones who have it as their primary group</summary>
    Task<(List<AdMember> Members, bool More)> Members(string group, CancellationToken stop);

    Task<AdGroup> CreateGroup(NewAdGroup form, CancellationToken stop);

    Task<string?> ChangeMembers(string group, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop);

    Task DeleteGroup(string group, CancellationToken stop);

    Task<(List<AdComputer> Computers, bool More)> Computers(CancellationToken stop);

    Task EnableComputer(string name, bool on, CancellationToken stop);

    Task DeleteComputer(string name, CancellationToken stop);

    /// <summary>people, groups and computers by name</summary>
    Task<List<AdMember>> Find(string? search, CancellationToken stop);
}
