using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeMail : IMailSender
{
    public string? Fails { get; set; }

    public List<MailNote> Sent { get; } = [];

    public List<MailSettings> With { get; } = [];

    public Task<string?> Send(MailSettings settings, MailNote note, CancellationToken stop)
    {
        if (Fails is not null)
        {
            return Task.FromResult<string?>(Fails);
        }

        Sent.Add(note);
        With.Add(settings);
        return Task.FromResult<string?>(null);
    }
}
