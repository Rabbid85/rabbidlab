namespace RabbidLab.Server;

public sealed partial class Alerts
{
    /// <summary>a test from a page. Never tried again, whoever sent it is looking at the answer</summary>
    public const string Test = "alert:test";
    public const string Help = "help.request";

    private const int MostWaiting = 500;
    private const int MostEntries = 2000;
    private const int LongestWait = 10; // minutes
    private static readonly TimeSpan KeepEntries = TimeSpan.FromDays(90);
    private static readonly TimeSpan GiveUp = TimeSpan.FromHours(24);

    private readonly JsonFile<AlertHistoryFile> history = folder.Json<AlertHistoryFile>("alert-history.json", JsonStyle.Compact);

    // by notification id. Not saved, a restart drops them
    private readonly Dictionary<string, Backlog> waiting = [];

    /// <summary>once per alert, whether it got through or not</summary>
    public event Action<string, MailNote>? Sent;

    /// <summary>it got through on a later try</summary>
    public event Action<MailNote, AlertEntry>? Resent;

    // Problems is by notification id, empty once everybody has it
    private sealed class Delivery(MailNote note, AlertEntry entry, int total, Dictionary<string, string> problems)
    {
        public MailNote Note => note;
        public AlertEntry Entry { get; set; } = entry;
        public int Total => total;
        public Dictionary<string, string> Problems => problems;
    }

    // what one notification still has to get, oldest first
    private sealed class Backlog(string problem, DateTime next)
    {
        public List<Delivery> Deliveries { get; } = [];
        public string Problem { get; set; } = problem;
        public DateTime Next { get; set; } = next;
        public int Tries { get; set; }
    }

    /// <summary>sends it to all of them at once, and tries again later where it didn't get through</summary>
    public async Task<(List<string> Went, List<string> Failed)> Send(
        string key,
        MailNote note,
        IReadOnlyList<string> to,
        CancellationToken stop)
    {
        var ids = to.Distinct().ToList();
        var answers = await Task.WhenAll(ids.Select(id => SendTo(id, key, note, stop)));

        var problems = new Dictionary<string, string>();
        for (var index = 0; index < ids.Count; index++)
        {
            if (answers[index] is { } problem)
            {
                problems[ids[index]] = problem;
            }
        }

        var went = ids.Where(id => !problems.ContainsKey(id)).Select(channels.Name).ToList();
        var failed = Lines(problems);
        var names = ids.Select(channels.Name).ToList();
        var entry = new AlertEntry(Now, key, TitleOf(note), names, Outcome(went.Count, failed.Count), Why(failed));
        Write(entry);
        Sent?.Invoke(key, note);

        // a help request nobody got: the person is told to send it again
        var isTheirs = key == Help && went.Count == 0;
        if (key != Test && !isTheirs)
        {
            KeepForLater(new Delivery(note, entry, ids.Count, problems));
        }
        return (went, failed);
    }

    public static string Outcome(int went, int failed)
    {
        if (failed == 0)
        {
            return "sent";
        }
        return went == 0 ? "failed" : "partial";
    }

    /// <summary>what didn't get through before, for the notifications whose turn it is</summary>
    public async Task Retry(CancellationToken stop)
    {
        List<string> due;
        lock (waiting)
        {
            DropOld();
            due = [.. waiting.Where(pair => pair.Value.Next <= Now).Select(pair => pair.Key)];
        }
        await Task.WhenAll(due.Select(id => Retry(id, stop)));
    }

    /// <summary>someone fixed the notification, don't make them wait</summary>
    public void RetrySoon(string channel)
    {
        lock (waiting)
        {
            if (waiting.TryGetValue(channel, out var backlog))
            {
                backlog.Next = Now;
                backlog.Tries = 0;
            }
        }
    }

    /// <summary>waits for quiet hours to end, that goes in the history too</summary>
    public void Held(string key, string title, IReadOnlyList<string> to) =>
        Write(new AlertEntry(Now, key, title, [.. to.Distinct().Select(channels.Name)], "held"));

    /// <summary>newest first</summary>
    public List<AlertEntry> History(int days, bool failed, string? find)
    {
        var since = Now.AddDays(-Math.Clamp(days, 1, 90));
        var words = find?.Trim() ?? "";
        bool Has(string text) => text.Contains(words, StringComparison.OrdinalIgnoreCase);

        lock (history.Gate)
        {
            return
            [
                .. history.Read().Entries
                    .Where(entry => entry.At >= since)
                    .Where(entry => !failed || entry.Outcome is "failed" or "partial")
                    .Where(entry => words.Length == 0 || Has(entry.Title) || entry.To.Any(Has))
                    .OrderByDescending(entry => entry.At)
                    .Take(500),
            ];
        }
    }

    private static string TitleOf(MailNote note) => note.Card?.Title ?? note.Subject;

    private static string? Why(List<string> failed) => failed.Count == 0 ? null : string.Join(" · ", failed);

    private List<string> Lines(Dictionary<string, string> problems) =>
        [.. problems.Select(pair => $"{channels.Name(pair.Key)}: {pair.Value}")];

    private async Task<string?> SendTo(string id, string key, MailNote note, CancellationToken stop)
    {
        // gets in line, or "back up" shows up before "down"
        if (key != Test && ProblemOf(id) is { } problem)
        {
            return problem;
        }
        return await channels.Send(id, note, stop);
    }

    private string? ProblemOf(string id)
    {
        lock (waiting)
        {
            return waiting.GetValueOrDefault(id)?.Problem;
        }
    }

    private void KeepForLater(Delivery delivery)
    {
        lock (waiting)
        {
            foreach (var (id, problem) in delivery.Problems.Where(pair => channels.Known(pair.Key)))
            {
                if (!waiting.TryGetValue(id, out var backlog))
                {
                    backlog = new Backlog(problem, Now.AddMinutes(1));
                    waiting[id] = backlog;
                }
                backlog.Deliveries.Add(delivery);
                if (backlog.Deliveries.Count > MostWaiting)
                {
                    backlog.Deliveries.RemoveAt(0);
                }
            }
        }
    }

    // under the lock
    private void DropOld()
    {
        foreach (var (id, backlog) in waiting.ToList())
        {
            backlog.Deliveries.RemoveAll(delivery => Now - delivery.Entry.At > GiveUp);
            if (backlog.Deliveries.Count == 0)
            {
                waiting.Remove(id);
            }
        }
    }

    private async Task Retry(string id, CancellationToken stop)
    {
        while (NextFor(id) is { } delivery)
        {
            if (await SendWaiting(id, delivery, stop) is not { } problem)
            {
                continue;
            }

            // nobody home, or do they only refuse this one?
            var other = NextFor(id, delivery);
            if (other is null || await SendWaiting(id, other, stop) is not null)
            {
                WaitLonger(id, problem);
                return;
            }
            if (await SendWaiting(id, delivery, stop) is not null)
            {
                Drop(id, delivery);
            }
        }
    }

    private async Task<string?> SendWaiting(string id, Delivery delivery, CancellationToken stop)
    {
        var problem = await channels.Send(id, delivery.Note, stop);
        if (problem is null)
        {
            SetArrived(id, delivery);
        }
        return problem;
    }

    private Delivery? NextFor(string id, Delivery? skip = null)
    {
        lock (waiting)
        {
            return waiting.GetValueOrDefault(id)?.Deliveries.FirstOrDefault(delivery => delivery != skip);
        }
    }

    private void SetArrived(string id, Delivery delivery)
    {
        lock (waiting)
        {
            delivery.Problems.Remove(id);
            var failed = Lines(delivery.Problems);
            var entry = delivery.Entry with
            {
                Outcome = Outcome(delivery.Total - failed.Count, failed.Count),
                Why = Why(failed),
            };
            Replace(delivery.Entry, entry);
            delivery.Entry = entry;
        }
        Drop(id, delivery);
        Resent?.Invoke(delivery.Note, delivery.Entry);
    }

    private void Drop(string id, Delivery delivery)
    {
        lock (waiting)
        {
            if (waiting.TryGetValue(id, out var backlog))
            {
                backlog.Deliveries.Remove(delivery);
                if (backlog.Deliveries.Count == 0)
                {
                    waiting.Remove(id);
                }
            }
        }
    }

    // 2, 4, 8, then every 10 minutes
    private void WaitLonger(string id, string problem)
    {
        lock (waiting)
        {
            if (waiting.TryGetValue(id, out var backlog))
            {
                backlog.Tries++;
                backlog.Next = Now.AddMinutes(Math.Min(Math.Pow(2, backlog.Tries), LongestWait));
                backlog.Problem = problem;
            }
        }
    }

    private void Write(AlertEntry entry)
    {
        lock (history.Gate)
        {
            var saved = history.Read();
            saved.Entries.Add(entry);
            saved.Entries.RemoveAll(one => one.At < Now - KeepEntries);
            if (saved.Entries.Count > MostEntries)
            {
                saved.Entries.RemoveRange(0, saved.Entries.Count - MostEntries);
            }
            history.Save(saved);
        }
    }

    private void Replace(AlertEntry old, AlertEntry entry)
    {
        lock (history.Gate)
        {
            var saved = history.Read();
            var index = saved.Entries.IndexOf(old);
            if (index >= 0)
            {
                saved.Entries[index] = entry;
                history.Save(saved);
            }
        }
    }
}
