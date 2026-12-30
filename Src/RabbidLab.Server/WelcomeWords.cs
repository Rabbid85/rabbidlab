namespace RabbidLab.Server;

/// <summary>what the bot says when members come and go</summary>
public static class WelcomeWords
{
    public const string Member = "{member}";
    public const string Server = "{server}";
    public const string Number = "{number}";

    // Discord's limit for one post
    private const int Longest = 2000;

    private static readonly Dictionary<string, string[]> Words = new()
    {
        [BotWelcome.Join] =
        [
            "{member} joined the party.",
            "Welcome, {member}. You are member {number} of {server}.",
            "{member} just arrived.",
            "Good to have you here, {member}.",
            "{member} is here.",
            "Everyone, this is {member}.",
            "{member} found the way in. Welcome.",
            "Make some room for {member}.",
        ],
        [BotWelcome.Agree] =
        [
            "{member} agreed to the rules and can see every channel now.",
            "{member} read the rules. Come on in.",
            "{member} is in.",
            "The channels are open for {member}.",
        ],
        [BotWelcome.Leave] =
        [
            "{member} left the server.",
            "{member} left the party.",
            "Goodbye, {member}.",
            "{member} is gone.",
        ],
        [BotWelcome.Kick] =
        [
            "{member} was removed from the server.",
            "{member} is no longer in {server}.",
            "{member} had to go.",
        ],
        [BotWelcome.Boost] =
        [
            "{member} boosted the server. Thank you.",
            "Thank you for the boost, {member}.",
            "{server} got a boost from {member}.",
        ],
    };

    /// <summary>the one the page shows, and starts yours from</summary>
    public static string First(string kind) => Words[kind][0];

    /// <summary>any of them but the last one</summary>
    public static string Pick(string kind, string? last)
    {
        var others = Words[kind].Where(words => words != last).ToArray();
        return others[Random.Shared.Next(others.Length)];
    }

    public static string Fill(string text, string member, string server, int number)
    {
        var full = text
            .Replace(Server, server)
            .Replace(Number, $"{number}")
            .Replace(Member, member);
        return full.Length > Longest ? full[..Longest] : full;
    }
}
