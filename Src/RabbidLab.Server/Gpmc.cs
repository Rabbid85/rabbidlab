namespace RabbidLab.Server;

/// <summary>who GPMC works as, and on which domain controller. No username is this computer</summary>
public sealed record GpmcTarget(string Domain, string Host, string Username, string Password);

public sealed record GpmcBackup(string Id, string Gpo, string Name, DateTime At, string? Comment);

/// <summary>AD or SYSVOL turned the account down</summary>
public sealed class GpmcDenied(string message) : Exception(message);

/// <summary>Group Policy Management, the engine behind gpmc.msc</summary>
public interface IGpmc
{
    /// <summary>whether it's installed on this server</summary>
    bool Here { get; }

    /// <summary>XML when it isn't HTML</summary>
    Task<string> Report(GpmcTarget target, string gpo, bool isHtml);

    /// <summary>gives back the new GPO's ID</summary>
    Task<string> Create(GpmcTarget target, string name);

    /// <summary>copies the settings, not the links</summary>
    Task<string> Copy(GpmcTarget target, string gpo, string name);

    Task Delete(GpmcTarget target, string gpo);

    Task<GpmcBackup> Backup(GpmcTarget target, string gpo, string folder, string comment);

    /// <summary>a deleted GPO comes back with the ID it had</summary>
    Task<string> Restore(GpmcTarget target, string folder, string backup);

    /// <summary>apply false leaves them Read, computers can't read the GPO without it</summary>
    Task SetApply(GpmcTarget target, string gpo, string trustee, bool apply);

    IReadOnlyList<GpmcBackup> Backups(string folder);
}

/// <summary>for Docker and Linux, it can only list the backups that are already there</summary>
public sealed class NoGpmc : IGpmc
{
    public bool Here => false;

    public Task<string> Report(GpmcTarget target, string gpo, bool isHtml) => throw new NotSupportedException();

    public Task<string> Create(GpmcTarget target, string name) => throw new NotSupportedException();

    public Task<string> Copy(GpmcTarget target, string gpo, string name) => throw new NotSupportedException();

    public Task Delete(GpmcTarget target, string gpo) => throw new NotSupportedException();

    public Task<GpmcBackup> Backup(GpmcTarget target, string gpo, string folder, string comment) => throw new NotSupportedException();

    public Task<string> Restore(GpmcTarget target, string folder, string backup) => throw new NotSupportedException();

    public Task SetApply(GpmcTarget target, string gpo, string trustee, bool apply) => throw new NotSupportedException();

    public IReadOnlyList<GpmcBackup> Backups(string folder) => GpmcFiles.Backups(folder);
}
