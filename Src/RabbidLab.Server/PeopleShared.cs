using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>home folders on a share</summary>
public interface IHomeFolders
{
    /// <summary>the user gets full control, same as the Home folder box in ADUC. Gives back where it is</summary>
    Task<string> Create(string path, string sid, CancellationToken stop);

    /// <summary>gives back where it is now</summary>
    Task<string> Move(string path, string intoFolder, CancellationToken stop);

    /// <summary>gone for good, there's no recycle bin on a share</summary>
    Task Delete(string path, CancellationToken stop);
}

/// <summary>email to one person</summary>
public interface IPersonMail
{
    /// <summary>null when it went, or why it didn't</summary>
    Task<string?> Send(string to, MailNote note, CancellationToken stop);
}

/// <summary>goes out through the first email notification in Settings that works</summary>
public sealed class PersonMail(Channels channels) : IPersonMail
{
    public Task<string?> Send(string to, MailNote note, CancellationToken stop) =>
        Words.Blank(to) is { } address && address.Contains('@')
            ? channels.SendTo(address, note, stop)
            : Task.FromResult<string?>("There is no email address to send to.");
}
