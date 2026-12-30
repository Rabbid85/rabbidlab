namespace RabbidLab.Updater;

/// <summary>how often it looks, how long it waits, and the key a release has to be signed with</summary>
public sealed class UpdateOptions
{
    public TimeSpan Every { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>nothing installs this soon after a start, the source hasn't answered yet</summary>
    public TimeSpan SettleTime { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>how long the console counts as in use after somebody did something in it</summary>
    public TimeSpan InUseFor { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>a version that failed isn't tried again by itself for this long</summary>
    public TimeSpan RetryAfter { get; set; } = TimeSpan.FromHours(6);

    /// <summary>Check for updates uses the last answer while it's newer than this</summary>
    public TimeSpan AskAgainAfter { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>a page that opens asks again when the last answer is older than this</summary>
    public TimeSpan CheckWhenOpened { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>the same for a page that stays open</summary>
    public TimeSpan CheckWhileOpen { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>for the whole download</summary>
    public TimeSpan DownloadLimit { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>without a single byte arriving</summary>
    public TimeSpan StallAfter { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>once nothing else is left, a piece this slow is asked for a second time</summary>
    public TimeSpan RaceAfter { get; set; } = TimeSpan.FromSeconds(4);

    /// <summary>before a failed piece is asked for again, longer after every failure</summary>
    public TimeSpan RetryPieceAfter { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Setup restarts the console within this</summary>
    public TimeSpan InstallWait { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>every open page hears about the installation before Setup stops the console</summary>
    public TimeSpan Announce { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>tests sign with their own</summary>
    public string ReleasePublicKey { get; set; } = Release.ReleaseKey;
}
