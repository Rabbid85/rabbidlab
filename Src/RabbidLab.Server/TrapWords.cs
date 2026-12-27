namespace RabbidLab.Server;

/// <summary>Channel names and warnings for the honeypot, picked at random so spam bots cannot learn to skip one.</summary>
public static class TrapWords
{
    // Never "honeypot" or "trap": some spam bots skip channels with those names.
    public static readonly string[] Names =
    [
        "do-not-post", "do-not-post-here", "do-not-type-here", "do-not-chat-here", "do-not-write-here", "do-not-message-here", "dont-post-here", "dont-type-in-here", "dont-chat-in-here", "dont-send-anything",
        "no-posting", "no-posting-here", "no-typing", "no-typing-here", "no-chatting", "no-chatting-here", "no-messages", "no-messages-here", "no-talking-here", "not-a-chat-channel",
        "not-for-chatting", "not-for-messages", "posting-not-allowed", "typing-not-allowed", "talking-not-allowed", "messages-not-allowed", "keep-this-empty", "keep-it-empty", "leave-this-empty", "leave-this-alone",
        "nothing-goes-here", "nothing-to-post-here", "please-dont-post", "please-dont-type", "please-dont-chat", "seriously-dont-post", "stay-out-of-here", "stop-dont-post", "stop-dont-type", "wrong-channel-dont-post",
    ];

    /// <summary>What the warning says until its wording is switched.</summary>
    public const string Title = "DO NOT SEND MESSAGES IN THIS CHANNEL";
    public const string Text = "This channel is used to catch spam bots. Any messages sent here will result in **an immediate ban**.";

    // {done} is banned or kicked, {act} is ban or kick.
    private static readonly string[] Titles =
    [
        "DO NOT SEND MESSAGES IN THIS CHANNEL", "DO NOT TYPE HERE", "DO NOT CHAT HERE", "DO NOT WRITE ANYTHING IN HERE", "STOP. DO NOT POST HERE", "WARNING: DO NOT POST IN THIS CHANNEL", "NO MESSAGES IN THIS CHANNEL", "KEEP THIS CHANNEL EMPTY",
        "THIS IS NOT A CHAT CHANNEL", "THIS CHANNEL IS NOT FOR CHATTING", "LEAVE THIS CHANNEL ALONE", "YOU WILL BE {done} IF YOU TYPE HERE", "TYPE HERE AND YOU ARE {done}", "POST HERE AND YOU ARE {done}", "ONE MESSAGE HERE GETS YOU {done}", "ANYONE WHO POSTS HERE IS {done}",
    ];

    private static readonly string[] Why =
    [
        "This channel is used to catch spam bots.", "This channel is here to catch spam bots and hacked accounts.", "Spam bots post in every channel they find, and this one is waiting for them.", "Only spam bots post in here.", "Nobody has a reason to post in here, except a spam bot.",
        "This is how the server finds spam bots.", "It looks like any other channel to a spam bot. It is not.",
    ];

    private static readonly string[] What =
    [
        "Any message sent here will result in **an immediate {act}**.", "Whoever posts here is **{done} right away**.", "Send anything and you are **{done} automatically**.", "Posting here gets you **{done} on the spot**.", "One message is enough to get **{done}**.",
        "Everyone who types here is **{done}**, with no second chance.", "It does not matter what you write: you will be **{done}**.",
    ];

    /// <summary>A name that no channel in the server has now, so it is never the one it had.</summary>
    public static string Name(IEnumerable<string> taken) => Pick(Names.Except(taken));

    /// <summary>A title and a text. The title is never the last one.</summary>
    public static (string Title, string Text) Warning(string act, string last)
    {
        var (verb, done) = act == BotTrap.Kick ? ("kick", "kicked") : ("ban", "banned");
        return (Pick(Titles.Select(t => t.Replace("{done}", done.ToUpperInvariant())).Where(t => t != last)), $"{Pick(Why)} {Pick(What).Replace("{act}", verb).Replace("{done}", done)}");
    }

    /// <summary>The same words for a ban or a kick.</summary>
    public static string For(string act, string text) => act == BotTrap.Kick ? text.Replace("BANNED", "KICKED").Replace("banned", "kicked").Replace("immediate ban", "immediate kick")
        : text.Replace("KICKED", "BANNED").Replace("kicked", "banned").Replace("immediate kick", "immediate ban");

    private static string Pick(IEnumerable<string> from)
    {
        var all = from.ToArray();
        return all.Length > 0 ? all[Random.Shared.Next(all.Length)] : Names[0];
    }
}
