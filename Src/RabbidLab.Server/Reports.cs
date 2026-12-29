using System.Globalization;

namespace RabbidLab.Server;

/// <summary>the activity report by email: its schedule, sending it, and the ones that went out</summary>
public sealed class Reports(DataFolder folder, ActivityLog activity, Channels channels, TimeProvider clock)
{
    public static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);

    private const int MaxTries = 3;
    private const int MaxChannels = 10;
    private const int MaxKept = 100;
    private const int DaysKept = 365;

    private readonly JsonFile<ReportsFile> file = folder.Json<ReportsFile>("reports.json", JsonStyle.Indented);
    private readonly SemaphoreSlim oneAtATime = new(1, 1);

    public static string ScheduledBy => Product.Title + " (scheduled report)";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private TimeZoneInfo Zone => clock.LocalTimeZone;
    private DateTime LocalNow => Zone.ToLocal(Now);

    /// <summary>a copy, without the channels that were deleted</summary>
    public ReportSettings Settings()
    {
        lock (file.Gate)
        {
            var settings = file.Read().Activity.Copy();
            settings.To = OnlyEmails(settings.To);
            return settings;
        }
    }

    private List<string> OnlyEmails(IEnumerable<string> ids)
    {
        var emails = channels.Emails().Select(email => email.Id).ToHashSet();
        return [.. ids.Where(emails.Contains).Distinct()];
    }

    /// <summary>gives back what's wrong with it, or null</summary>
    public string? Save(ReportForm form)
    {
        lock (file.Gate)
        {
            var old = Settings();
            var changed = Changed(old, form);
            if (Problem(changed) is { } problem)
            {
                return problem;
            }

            var isNewTime = (changed.Every, changed.Day, changed.Hour) != (old.Every, old.Day, old.Hour);
            if (isNewTime || changed.On && !old.On)
            {
                changed.Finished(Now);
            }

            var saved = file.Read();
            saved.Activity = changed;
            file.Save(saved);
        }
        return null;
    }

    private ReportSettings Changed(ReportSettings old, ReportForm form)
    {
        var changed = old.Copy();
        changed.On = form.On ?? old.On;
        changed.Every = form.Every ?? old.Every;
        changed.Hour = form.Hour ?? old.Hour;
        changed.Covers = form.Covers ?? old.Covers;
        changed.To = form.To is null ? old.To : OnlyEmails(form.To);

        // daily has no day, so the old one stays for when it's weekly again
        if (changed.Every != "daily")
        {
            changed.Day = form.Day ?? old.Day;
        }
        return changed;
    }

    private static string? Problem(ReportSettings settings)
    {
        if (!ReportSchedule.Everys.Contains(settings.Every))
        {
            return "Select how often to send the report.";
        }

        var lastDay = settings.Every == "monthly" ? 28 : 7;
        var hasDay = settings.Every == "daily" || settings.Day >= 1 && settings.Day <= lastDay;
        if (!hasDay || settings.Hour is < 0 or > 23 || !ReportSchedule.Spans.Contains(settings.Covers))
        {
            return "Select one of the listed options.";
        }
        return settings.To.Count > MaxChannels ? $"Select up to {MaxChannels} email notifications." : null;
    }

    // --- the page ---
    public object View()
    {
        var settings = Settings();
        List<ReportSent> sent;
        lock (file.Gate)
        {
            sent = [.. file.Read().Sent];
        }
        sent.Reverse();

        return new
        {
            activity = new
            {
                settings.On,
                settings.Every,
                settings.Day,
                settings.Hour,
                settings.Covers,
                settings.To,
                next = NextWords(settings),
                words = ReportSchedule.Words(settings),
            },
            emails = channels.Emails(),
            sent = sent.Select(SentView),
        };
    }

    private string? NextWords(ReportSettings settings)
    {
        if (!settings.On || settings.To.Count == 0)
        {
            return null;
        }
        var next = ReportSchedule.Next(settings, LocalNow);
        return $"{next.ToString("dddd, MMM d", CultureInfo.InvariantCulture)} at {ReportSchedule.Hour(next.Hour)}";
    }

    private object SentView(ReportSent report) => new
    {
        report.Id,
        report.At,
        report.From,
        report.Until,
        period = PeriodWords(report.From, report.Until),
        report.Entries,
        report.To,
        report.Outcome,
        report.Why,
        report.By,
        type = TypeOf(report),
    };

    private static string TypeOf(ReportSent report)
    {
        if (report.Test)
        {
            return "test";
        }
        return report.By == ScheduledBy ? "scheduled" : "again";
    }

    private string PeriodWords(DateTime from, DateTime until) => ReportSchedule.PeriodWords(Zone.ToLocal(from), Zone.ToLocal(until));

    // --- sending ---
    /// <summary>sends the one that's due, null when there isn't one</summary>
    public async Task<ReportSent?> Tick(CancellationToken stop)
    {
        await oneAtATime.WaitAsync(stop);
        try
        {
            return await SendDue(stop);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    private async Task<ReportSent?> SendDue(CancellationToken stop)
    {
        var settings = Settings();
        var ran = settings.Ran is { } utc ? Zone.ToLocal(utc) : (DateTime?) null;
        if (ReportSchedule.Due(settings, LocalNow, ran) is not { } run || Now - settings.Tried < Retry)
        {
            return null;
        }

        var (from, until) = ReportSchedule.Period(settings, run);
        ReportSent? sent = null;
        try
        {
            var report = new Period(Zone.ToUtc(from), Zone.ToUtc(until), IsTest: false);
            sent = await Send(report, settings.To, new ReportSender(ScheduledBy, null), stop);
            return sent;
        }
        finally
        {
            Tried(isSent: sent is not null && sent.Outcome != "failed");
        }
    }

    private void Tried(bool isSent)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var settings = saved.Activity;
            if (isSent || settings.Tries + 1 >= MaxTries)
            {
                settings.Finished(Now);
            }
            else
            {
                settings.Tries++;
                settings.Tried = Now;
            }
            file.Save(saved);
        }
    }

    /// <summary>with today's entries so far</summary>
    public Task<ReportSent> Test(IReadOnlyList<string> to, int covers, ReportSender sender, CancellationToken stop)
    {
        var from = Zone.ToUtc(LocalNow.Date.AddDays(-covers));
        return Send(new Period(from, null, IsTest: true), to, sender, stop);
    }

    /// <summary>the same days to the same channels. A test covers up to now again</summary>
    public async Task<ReportSent?> Again(string id, ReportSender sender, CancellationToken stop)
    {
        ReportSent? old;
        lock (file.Gate)
        {
            old = file.Read().Sent.Find(report => report.Id == id);
        }
        if (old is null)
        {
            return null;
        }
        return await Send(new Period(old.From, old.Test ? null : old.Until, old.Test), old.ToIds, sender, stop);
    }

    // no Until means up to now
    private sealed record Period(DateTime From, DateTime? Until, bool IsTest);

    private async Task<ReportSent> Send(Period period, IReadOnlyList<string> to, ReportSender sender, CancellationToken stop)
    {
        var entries = activity.FindAll(new ActivityFilter(Since: period.From, Until: period.Until));
        var until = period.Until ?? Now;
        var words = PeriodWords(period.From, until);
        var note = ReportMail.Build(entries, words, Zone, period.IsTest);

        List<string> ids = [.. to.Distinct()];
        var (sentTo, failed) = await SendTo(ids, note, stop);

        var what = period.IsTest ? "a test Activity report" : "the Activity report";
        if (sentTo.Count > 0)
        {
            var detail = $"{words}, {PlainText.Count(entries.Count, "entry", "entries")}";
            Log(sender, $"Sent {what} to {PlainText.Listed(sentTo)}", "ok", detail);
        }
        foreach (var (name, why) in failed)
        {
            Log(sender, $"Could not send {what} to {name}", "failed", why);
        }

        var sent = new ReportSent(
            Ids.New(),
            Now,
            period.From,
            until,
            entries.Count,
            [.. sentTo, .. failed.Select(channel => channel.Name)],
            ids,
            Outcome(sentTo.Count, failed.Count),
            failed.Count == 0 ? null : string.Join(" · ", failed.Select(channel => $"{channel.Name}: {channel.Why}")),
            period.IsTest,
            sender.By);
        Keep(sent);
        return sent;
    }

    private async Task<(List<string> SentTo, List<(string Name, string Why)> Failed)> SendTo(
        List<string> ids,
        MailNote note,
        CancellationToken stop)
    {
        var emails = channels.Emails().Select(email => email.Id).ToHashSet();
        var sentTo = new List<string>();
        var failed = new List<(string Name, string Why)>();

        foreach (var id in ids)
        {
            var problem = emails.Contains(id)
                ? await channels.Send(id, note, stop)
                : "This is not an email notification, or it was deleted.";

            if (problem is null)
            {
                sentTo.Add(channels.Name(id));
            }
            else
            {
                failed.Add((channels.Name(id), problem));
            }
        }
        return (sentTo, failed);
    }

    private void Log(ReportSender sender, string title, string result, string detail) =>
        activity.Record(sender.By, sender.Address, "admin", "report.send", title, result, detail);

    private static string Outcome(int sent, int failed)
    {
        if (failed == 0)
        {
            return "sent";
        }
        return sent == 0 ? "failed" : "partial";
    }

    private void Keep(ReportSent report)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            saved.Sent.Add(report);
            saved.Sent.RemoveAll(old => old.At < Now.AddDays(-DaysKept));
            saved.Sent = [.. saved.Sent.TakeLast(MaxKept)];
            file.Save(saved);
        }
    }
}
