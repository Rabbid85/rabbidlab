namespace RabbidLab.Server;

/// <summary>Settings, Reports. Ran, Tries and Tried keep track of the run that's due, in UTC</summary>
public sealed class ReportSettings
{
    public bool On { get; set; }
    public string Every { get; set; } = "weekly";

    /// <summary>1 is Monday when it's weekly, the day of the month when it's monthly</summary>
    public int Day { get; set; } = 1;

    public int Hour { get; set; } = 8;
    public int Covers { get; set; } = 7;
    public List<string> To { get; set; } = [];

    public DateTime? Ran { get; set; }
    public int Tries { get; set; }
    public DateTime? Tried { get; set; }

    /// <summary>starts over from now, so a time that's already past doesn't go out</summary>
    public void Finished(DateTime now)
    {
        Ran = now;
        Tries = 0;
        Tried = null;
    }

    public ReportSettings Copy() => (ReportSettings) MemberwiseClone();
}

/// <summary>Until is not included. Outcome is sent, partial or failed</summary>
public sealed record ReportSent(
    string Id,
    DateTime At,
    DateTime From,
    DateTime Until,
    int Entries,
    List<string> To,
    List<string> ToIds,
    string Outcome,
    string? Why,
    bool Test,
    string By);

public sealed class ReportsFile
{
    public ReportSettings Activity { get; set; } = new();
    public List<ReportSent> Sent { get; set; } = [];
}

public sealed record ReportForm(bool? On, string? Every, int? Day, int? Hour, int? Covers, List<string>? To);

public sealed record ReportSender(string By, string? Address)
{
    public static ReportSender From(HttpContext context) => new(ActivityLog.Who(context), ActivityLog.Address(context));
}
