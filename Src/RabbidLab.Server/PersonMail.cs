using RabbidLab.Shared;

namespace RabbidLab.Server;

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
