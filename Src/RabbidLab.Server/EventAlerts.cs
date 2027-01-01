namespace RabbidLab.Server;

/// <summary>the alerts people set up, and the ones that went off</summary>
public sealed partial class EventAlerts
{
    /// <summary>older than this is history, not an alert. A first read of a DC's log goes back weeks</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan KeepFired = TimeSpan.FromDays(90);
    private const int MostFired = 1000;

    private static readonly Dictionary<string, string> Plural = new()
    {
        ["account"] = "accounts",
        ["address"] = "addresses",
        ["computer"] = "computers",
    };

    private readonly Alerts alerts;
    private readonly Channels channels;
    private readonly TimeProvider clock;
    private readonly JsonFile<EventRulesFile> rules;
    private readonly JsonFile<FiredFile> fired;
    private readonly Lock countGate = new();

    // rule|account, for "5 times in 10 minutes"
    private readonly Dictionary<string, List<(DateTime At, string Value)>> counts = [];

    public EventAlerts(DataFolder folder, Alerts alerts, Channels channels, TimeProvider clock)
    {
        this.alerts = alerts;
        this.channels = channels;
        this.clock = clock;
        rules = folder.Json<EventRulesFile>("alert-rules.json", JsonStyle.Indented);
        fired = folder.Json<FiredFile>("alerts-fired.json", JsonStyle.Compact);
        alerts.Resent += UpdateOutcome;
    }

    /// <summary>a rule changed, or an alert went off or got acknowledged</summary>
    public event Action? Changed;

    /// <summary>names of the watched programs. Watching fills this in, it needs us first</summary>
    public Func<IReadOnlyList<string>> Programs { get; set; } = () => [];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static string NameOf(EventRule rule) =>
        rule.Name.Length > 0 ? rule.Name : AlertEvents.Get(rule.Event)?.Name ?? rule.Event;

    public List<FiredAlert> Fired(int max = 300)
    {
        lock (fired.Gate)
        {
            return [.. fired.Read().Fired.OrderByDescending(alert => alert.At).Take(max)];
        }
    }

    /// <summary>null acknowledges every new one. The answer is how many</summary>
    public int Ack(IReadOnlyCollection<string>? ids, string by)
    {
        int count;
        lock (fired.Gate)
        {
            var file = fired.Read();
            var open = file.Fired
                .Where(alert => alert.State == "new" && (ids is null || ids.Contains(alert.Id)))
                .ToList();
            foreach (var alert in open)
            {
                alert.Acknowledge(by, Now);
            }

            count = open.Count;
            if (count > 0)
            {
                fired.Save(file);
            }
        }
        if (count > 0)
        {
            Changed?.Invoke();
        }
        return count;
    }

    /// <summary>approves or dismisses the workflow an alert wants to run. The page already started it. The answer is why not</summary>
    public string? Approve(string id, string state, string by, string? run)
    {
        if (state is not ("approved" or "dismissed"))
        {
            return "Select approve or dismiss.";
        }

        lock (fired.Gate)
        {
            var file = fired.Read();
            var alert = file.Fired.FirstOrDefault(one => one.Id == id);
            if (alert is null)
            {
                return "Alert not found.";
            }
            if (alert.Approval != "waiting")
            {
                return "This alert has no workflow waiting.";
            }

            alert.Approval = state;
            alert.ApprovalBy = by;
            alert.Run = run;
            if (alert.State == "new")
            {
                alert.Acknowledge(by, Now);
            }
            fired.Save(file);
        }
        Changed?.Invoke();
        return null;
    }

    /// <summary>something happened. The answer is how many alerts went off</summary>
    public async Task<int> Handle(AlertFact fact, CancellationToken stop)
    {
        var at = fact.At ?? Now;
        if (Now - at > Recent)
        {
            return 0;
        }

        var count = 0;
        foreach (var rule in Waiting(fact))
        {
            if (rule.Times <= 1)
            {
                await Fire(rule, fact, stop);
                count++;
            }
            else if (CountUp(rule, fact, at) is { } reached)
            {
                await Fire(rule, fact with { Text = $"{reached} in {rule.Minutes} minutes. {fact.Text}" }, stop);
                count++;
            }
        }
        return count;
    }

    /// <summary>an update that didn't install, told once</summary>
    public async Task UpdateFailed(string version, string message, CancellationToken stop)
    {
        if (told.TryAdd($"{UpdateKey}{version}|{message}", true))
        {
            await Handle(new("rl.update", $"{Product.Title} {version} failed to install", message), stop);
        }
    }

    /// <summary>quiet hours are over, out they go</summary>
    public async Task SendHeld(CancellationToken stop)
    {
        if (alerts.Quiet(Now))
        {
            return;
        }

        List<FiredAlert> held;
        lock (fired.Gate)
        {
            held = [.. fired.Read().Fired.Where(alert => alert.Sent == "held")];
        }
        foreach (var alert in held)
        {
            var rule = Rule(alert.Rule);
            var to = rule is null ? [] : ChannelsFor(rule);
            if (to.Count > 0)
            {
                await Send(alert, rule!, to, stop);
            }
            else
            {
                alert.Sent = "nobody";
            }

            // saved one by one, a restart halfway shouldn't send them all again
            SaveFired();
        }
        if (held.Count > 0)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>sends a test. The answer is why it didn't go</summary>
    public async Task<string?> Test(string id, CancellationToken stop)
    {
        if (Rule(id) is not { } rule)
        {
            return "Alert not found. It may have been deleted.";
        }
        var to = ChannelsFor(rule);
        if (to.Count == 0)
        {
            return "This alert is not sent anywhere. Select a notification for it first.";
        }

        var note = Note(rule, $"Test: {NameOf(rule)}", $"This is a test of an alert from {Product.Title}.", Now);
        var (_, failed) = await alerts.Send(Alerts.Test, note, to, stop);
        return failed.Count == 0 ? null : string.Join(" · ", failed);
    }

    // null until it's happened often enough, then "5 times" and it starts over
    private string? CountUp(EventRule rule, AlertFact fact, DateTime at)
    {
        var isDistinct = rule.Distinct.Length > 0;
        var key = $"{rule.Id}|{RuleMatch.CountBy(rule.Per, fact)}";
        lock (countGate)
        {
            if (!counts.TryGetValue(key, out var seen))
            {
                seen = [];
                counts[key] = seen;
            }
            seen.Add((at, isDistinct ? RuleMatch.CountBy(rule.Distinct, fact) : ""));
            seen.RemoveAll(one => (at - one.At).TotalMinutes > rule.Minutes);

            var reached = isDistinct
                ? seen.Select(one => one.Value).Where(value => value.Length > 0).Distinct().Count()
                : seen.Count;
            if (reached < rule.Times)
            {
                return null;
            }
            counts.Remove(key);
            return isDistinct ? $"{reached} different {Plural[rule.Distinct]}" : $"{reached} times";
        }
    }

    // someone guessing names would fill this up for good
    private void DropOldCounts()
    {
        var minutes = Rules().ToDictionary(rule => rule.Id, rule => rule.Minutes);
        lock (countGate)
        {
            foreach (var (key, seen) in counts.ToList())
            {
                var within = minutes.GetValueOrDefault(key.Split('|')[0]);
                if ((Now - seen[^1].At).TotalMinutes > within)
                {
                    counts.Remove(key);
                }
            }
        }
    }

    private async Task Fire(EventRule rule, AlertFact fact, CancellationToken stop)
    {
        var isAboutSomeone = (fact.Subject ?? fact.SubjectName) is not null;
        var alert = new FiredAlert
        {
            Id = Ids.New(),
            Rule = rule.Id,
            Event = rule.Event,
            At = Now,
            Title = fact.Title,
            Text = fact.Text,
            Severity = rule.Severity,
            Subject = fact.Subject,
            SubjectName = fact.SubjectName,
            Sighting = fact.Sighting,
            Approval = rule.Workflow is not null && isAboutSomeone ? "waiting" : null,
        };

        var to = ChannelsFor(rule);
        if (to.Count == 0)
        {
            alert.Sent = "nobody";
        }
        else if (!rule.Quiet && alerts.Quiet(Now))
        {
            alert.Sent = "held";
            alerts.Held(KeyOf(rule), alert.Title, to);
        }
        else
        {
            await Send(alert, rule, to, stop);
        }

        AddFired(alert);
        Changed?.Invoke();
    }

    private void AddFired(FiredAlert alert)
    {
        lock (fired.Gate)
        {
            var file = fired.Read();
            file.Fired.Add(alert);
            file.Fired.RemoveAll(one => one.At < Now - KeepFired);
            if (file.Fired.Count > MostFired)
            {
                file.Fired = [.. file.Fired.OrderByDescending(one => one.At).Take(MostFired)];
            }
            fired.Save(file);
        }
    }

    private void SaveFired()
    {
        lock (fired.Gate)
        {
            fired.Save(fired.Read());
        }
    }

    private async Task Send(FiredAlert alert, EventRule rule, List<string> to, CancellationToken stop)
    {
        var note = Note(rule, alert.Title, alert.Text, alert.At) with { Sighting = alert.Sighting };
        var (went, failed) = await alerts.Send(KeyOf(rule), note, to, stop);
        alert.Sent = Alerts.Outcome(went.Count, failed.Count);
        alert.Why = failed.Count == 0 ? null : string.Join(" · ", failed);
    }

    // it got through on a later try
    private void UpdateOutcome(MailNote note, AlertEntry entry)
    {
        lock (fired.Gate)
        {
            var file = fired.Read();
            var alert = file.Fired.FirstOrDefault(one => one.At == note.Card?.When && one.Title == note.Card.Title);
            if (alert is null)
            {
                return;
            }
            alert.Sent = entry.Outcome;
            alert.Why = entry.Why;
            fired.Save(file);
        }
        Changed?.Invoke();
    }

    private static string KeyOf(EventRule rule) => $"alert:{rule.Event}";

    private List<string> ChannelsFor(EventRule rule) => [.. rule.To.Concat(channels.BySeverity(rule.Severity)).Distinct()];

    private static MailNote Note(EventRule rule, string title, string text, DateTime at)
    {
        var name = NameOf(rule);
        var severity = PlainText.UpperFirst(rule.Severity);
        var tone = rule.Severity switch
        {
            "critical" => "down",
            "info" => "note",
            _ => "warn",
        };

        var facts = new List<(string, string)>();
        if (text.Length > 0)
        {
            facts.Add(("What happened", text));
        }
        facts.Add(("Alert", name));
        facts.Add(("Severity", severity));
        if ((rule.AboutName ?? rule.About) is { } about)
        {
            facts.Add(("About", about));
        }

        var card = new AlertCard(tone, title, text, [new("🔔 Alert", [name, severity])], Product.Lab, at, rule.Severity)
        {
            Summary = rule.Event == Watching.Event ? Watching.Marked(text) : null,
            Page = "alerts",
        };
        return new MailNote(title, tone, facts, card);
    }
}
