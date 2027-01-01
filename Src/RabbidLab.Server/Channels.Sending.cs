namespace RabbidLab.Server;

public sealed partial class Channels
{
    /// <summary>the answer is why it didn't go</summary>
    public async Task<string?> Send(string id, MailNote note, CancellationToken stop)
    {
        if (Find(id) is not { } channel)
        {
            return Gone;
        }

        var problem = await Post(channel, note, stop);
        lock (file.Gate)
        {
            // could be gone or changed by now
            var saved = Read();
            if (saved.Channels.FirstOrDefault(one => one.Id == id) is { } current)
            {
                current.LastTried = Now;
                current.LastProblem = problem;
                current.LastSent = problem is null ? Now : current.LastSent;
                file.Save(saved);
            }
        }
        return problem;
    }

    /// <summary>whether we can email one person</summary>
    public bool CanEmail => MailToUse() is not null;

    /// <summary>emails one person with the first mail server that's set up</summary>
    public async Task<string?> SendTo(string address, MailNote note, CancellationToken stop)
    {
        if (MailToUse() is not { } settings)
        {
            return "No email notification is set up. Add one in Settings > Notifications.";
        }
        return await mail.Send(settings.For(address), note, stop);
    }

    public async Task<string?> Test(ChannelTestForm form, CancellationToken stop)
    {
        var old = Find(form.Id);
        if (form.Id is not null && old is null)
        {
            return Gone;
        }

        if (form.Form is null)
        {
            return old is null ? Gone : await Send(old.Id, TestNote(), stop);
        }

        // not saved, so it can go without a name
        var name = string.IsNullOrWhiteSpace(form.Form.Name) ? "Test" : form.Form.Name;
        var (channel, problem) = Build(form.Form with { Name = name }, old, []);
        return channel is null ? problem : await Post(channel, TestNote(), stop);
    }

    private static MailNote TestNote()
    {
        List<AlertSection> sections =
        [
            new("🔔 What you will receive",
            [
                "An alert when a sensor or link goes down, and another when it is back up",
                "Reminders while it stays down, if the alert rule repeats",
            ]),
        ];
        var card = new AlertCard(
            "test",
            "This notification is working",
            "Alerts will be sent to this notification.",
            sections,
            "Sent from Settings > Notifications")
        {
            Page = "settings/notifications",
        };
        return new MailNote($"Test from {Product.Lab}", "note", [("Message", "This is a test. Alerts will look like this.")], card);
    }

    private MailSettings? MailToUse() => All()
        .Where(channel => channel.Kind == "email")
        .Select(channel => channel.Mail)
        .FirstOrDefault(settings => settings is not null && Mail.Ready(settings));

    private async Task<string?> Post(Channel channel, MailNote note, CancellationToken stop)
    {
        if (channel.Kind == Console)
        {
            banners.Raise(note);
            return null;
        }
        if (channel.Kind == "email")
        {
            return await mail.Send(channel.Mail ?? new MailSettings(), note, stop);
        }
        return secrets.TryDecrypt(channel.Url) is { } url
            ? await sender.Send(channel.Kind, url, note, stop)
            : "The stored address could not be decrypted. Enter it again.";
    }
}
