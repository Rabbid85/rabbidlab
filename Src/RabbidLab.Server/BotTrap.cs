using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>the honeypot: a channel nobody should post in, and what happens to whoever does</summary>
public sealed class BotTrap : IJsonOnDeserialized
{
    public const int LookNow = 2;
    public const string Ban = "ban";
    public const string Kick = "kick";

    public string? Channel { get; set; }
    public string Act { get; set; } = Ban;

    /// <summary>how many hours of the account's messages are deleted with it</summary>
    public int Hours { get; set; } = 24;
    public int Caught { get; set; }

    /// <summary>the warning in the channel, and what it says now</summary>
    public string? Post { get; set; }
    public string Title { get; set => field = value.Length > 0 ? value : TrapWords.Title; } = TrapWords.Title;
    public string Text { get; set => field = value.Length > 0 ? value : TrapWords.Text; } = TrapWords.Text;

    /// <summary>how the posted warning looks, an older look is posted again</summary>
    public int Look { get; set; }

    public TrapTurn Words { get; set; } = new();
    public TrapTurn Name { get; set; } = new() { Often = TrapTurn.Week };

    /// <summary>who is never banned or kicked, besides staff</summary>
    public List<BotSpared> Spared { get; set; } = [];

    // files from before 1.1.595 had one schedule in days for both, 0 was never
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Days { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Changed { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Own { get; set; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Days is not { } days)
        {
            return;
        }

        if (Channel is null)
        {
            Words.Own = Own == true;
        }
        else
        {
            Words = FromDays(days, days == 0 || Own == true);
            Name = FromDays(days, days == 0);
        }

        Days = null;
        Changed = null;
        Own = null;
    }

    private TrapTurn FromDays(int days, bool own)
    {
        var since = Changed ?? default;
        var local = since.ToLocalTime();
        return new TrapTurn
        {
            Own = own,
            Often = days == 7 ? TrapTurn.Week : TrapTurn.Day,
            On = local.DayOfWeek,
            At = $"{local.Hour:00}:{local.Minute / 30 * 30:00}",
            Since = since,
        };
    }
}

/// <summary>a member or role the honeypot leaves alone, with the name it had when it was added</summary>
public sealed record BotSpared(string Id, string Name, bool Role);
