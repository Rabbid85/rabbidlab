namespace RabbidLab.Server;

/// <summary>a notification: email, a chat webhook, ntfy, any webhook or the banner in the console</summary>
public sealed class Channel
{
    public string Id { get; set; } = "";

    /// <summary>one of Channels.Kinds, or console</summary>
    public string Kind { get; set; } = "webhook";
    public string Name { get; set; } = "";

    /// <summary>encrypted, whoever has it can post there</summary>
    public string Url { get; set; } = "";
    public MailSettings? Mail { get; set; }

    /// <summary>gets every alert of this severity and worse: critical, warning, info, or empty for none</summary>
    public string Level { get; set; } = "";

    /// <summary>from before alert types: new sensors started with it</summary>
    public bool OnForNew { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    public DateTime? LastTried { get; set; }
    public DateTime? LastSent { get; set; }
    public string? LastProblem { get; set; }
}

public sealed class ChannelsFile
{
    public List<Channel> Channels { get; set; } = [];

    /// <summary>from before email was a notification like the others</summary>
    public bool EmailOnForNew { get; set; } = true;
    public bool MailMoved { get; set; }
}

/// <summary>an empty url, password or secret keeps the saved one</summary>
public sealed record ChannelForm(string? Kind, string? Name, string? Url, bool? OnForNew = null, MailForm? Mail = null);

/// <summary>a saved one, a new one as typed, or a saved one with changes nobody saved yet</summary>
public sealed record ChannelTestForm(string? Id, ChannelForm? Form);

public sealed record ChannelLevelForm(string? Level);

public sealed record EmailNote(string Id, string Name, bool Ready, IReadOnlyList<string> To);

public interface IChannelSender
{
    /// <summary>the answer is why it didn't go</summary>
    Task<string?> Send(string kind, string url, MailNote note, CancellationToken stop);
}
