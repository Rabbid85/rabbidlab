namespace RabbidLab.Server;

/// <summary>what the menus on Users, Groups and Computers do</summary>
public interface IDirectoryActions
{
    /// <summary>gives back the new place, readable</summary>
    Task<string> MoveObject(string dn, string ou, CancellationToken stop);

    /// <summary>gives back what didn't work out, if anything</summary>
    Task<string?> ChangeMemberOf(string dn, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop);

    /// <summary>gives back the names of the fields that changed</summary>
    Task<List<string>> EditObject(ObjectEdit form, CancellationToken stop);

    Task<AdComputer> CreateComputer(NewAdComputer form, CancellationToken stop);

    Task<AdOu> CreateOu(NewAdOu form, CancellationToken stop);

    Task SetFlag(string username, string flag, bool on, CancellationToken stop);

    /// <summary>works until that day ends, null for never</summary>
    Task SetExpiry(string username, DateOnly? last, CancellationToken stop);

    /// <summary>gives back the names of the fields that changed</summary>
    Task<List<string>> Edit(string username, UserEdit form, CancellationToken stop);

    Task Rename(string username, string name, CancellationToken stop);

    /// <summary>gives back the new place, readable</summary>
    Task<string> Move(string username, string ou, CancellationToken stop);
}
