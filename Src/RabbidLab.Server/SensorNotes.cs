using System.Globalization;

namespace RabbidLab.Server;

/// <summary>what sensor alerts say. waiting is who stays quiet, with the one they wait on</summary>
public sealed class SensorNotes(
    List<Sensor> active,
    Dictionary<Sensor, Sensor> waiting,
    Func<Sensor, SensorState> stateOf,
    DateTime now)
{
    private const int MostNames = 8;
    private const int MostListed = 15;
    private const string SensorsPage = "sensors";
    private const string BackAfter = "Back up after ";

    /// <summary>down by itself, not because of what it depends on</summary>
    public List<Sensor> AllDown { get; } =
        [.. active.Where(sensor => stateOf(sensor).Status == "down" && !waiting.ContainsKey(sensor))];

    public MailNote Down(Sensor sensor, bool isRepeat)
    {
        var state = stateOf(sensor);
        var since = state.Since ?? now;
        var lasted = Span(now - since);
        var result = state.Note ?? "No response";
        var behind = NamesBehind(sensor);
        var others = NamesOf(AllDown.Where(other => other != sensor));
        var title = isRepeat ? $"{sensor.Name} is still down" : $"{sensor.Name} is down";
        var soFar = isRepeat ? "" : " so far";
        var downFor = $"Down for {lasted}{soFar}";

        List<(string, string)> facts =
        [
            ("Sensor", SensorKinds.Describe(sensor)),
            ("Group", GroupOf(sensor)),
            ("Down since", $"{Local(since)} ({lasted})"),
            ("Last result", result),
            ("Also down", Few(others)),
        ];
        List<AlertSection> sections =
        [
            new("🔴 What happened", [result, SensorKinds.Describe(sensor), downFor]),
        ];
        if (behind.Count > 0)
        {
            var verb = behind.Count == 1 ? "does" : "do";
            facts.Add(("Dependent sensors", Few(behind)));
            sections.Add(new("⏳ Dependent sensors", [$"{Few(behind)} {verb} not alert while this sensor is down"], NeedsHeading: true));
        }
        if (others.Count > 0)
        {
            sections.Add(new("🔻 Also down", [Few(others)], NeedsHeading: true));
        }
        sections.Add(new("📍 Where", [Where(sensor)]));

        var line = isRepeat ? "Down since {when}." : "Stopped responding at {when}.";
        var card = new AlertCard("down", title, line, sections, Product.Lab, since)
        {
            Summary = $"{line} **Down for {lasted}**{soFar}.",
            InSummary = [downFor],
            Page = SensorsPage,
        };
        return new MailNote(title, "down", facts, card);
    }

    /// <summary>several that went down around the same time</summary>
    public MailNote DownTogether(List<Sensor> sensors)
    {
        if (sensors.Count == 1)
        {
            return Down(sensors[0], isRepeat: false);
        }

        var times = sensors.Select(sensor => stateOf(sensor).Since ?? now).ToList();
        var first = times.Min();
        var spread = times.Max() - first;
        var isAtOnce = spread.TotalSeconds < 1;
        var others = NamesOf(AllDown.Except(sensors));
        var up = NamesOf(active.Where(sensor => stateOf(sensor).Status is "up" or "warn"));
        var stillUp = up.Count <= MostNames ? Few(up) : $"{up.Count} others";

        List<(string, string)> facts = [("Down", Few(NamesOf(sensors), 20))];
        List<AlertSection> sections =
        [
            new("🔴 Down", [.. sensors.Take(MostListed).Select(sensor => $"{sensor.Name}: {stateOf(sensor).Note ?? "no response"}")]),
        ];
        foreach (var sensor in sensors)
        {
            var behind = NamesBehind(sensor);
            if (behind.Count > 0)
            {
                facts.Add(($"Dependent on {sensor.Name}", Few(behind)));
                sections.Add(new($"⏳ Dependent on {sensor.Name}", [Few(behind)], NeedsHeading: true));
            }
        }
        facts.Add(("Since", $"{Local(first)} ({(isAtOnce ? "all at once" : $"all within {Span(spread)}")})"));
        if (others.Count > 0)
        {
            facts.Add(("Also down", Few(others)));
            sections.Add(new("🔻 Also down", [Few(others)], NeedsHeading: true));
        }
        facts.Add(("Still up", stillUp));
        sections.Add(new("🟢 Still up", [stillUp], NeedsHeading: true));

        var title = $"{sensors.Count} sensors are down";
        var line = isAtOnce ? "All went down at {when}." : $"All went down within {Span(spread)} of {{when}}.";
        var card = new AlertCard("many", title, line, sections, Product.Lab, first)
        {
            Summary = AlertCard.Bold(line, "All went down"),
            Page = SensorsPage,
        };
        return new MailNote(title, "down", facts, card);
    }

    public static MailNote BackUp(Sensor sensor, SensorState state, DateTime now)
    {
        var title = $"{sensor.Name} is back up";
        var outage = state.Events.FindLast(entry => entry.What == "up")?.Text ?? "Back up";
        var what = SensorKinds.Describe(sensor);
        List<(string, string)> facts =
        [
            ("Sensor", what),
            ("Group", GroupOf(sensor)),
            ("What happened", outage),
            ("Response time", state.Ms is null ? "Unknown" : $"{state.Ms} ms"),
        ];
        List<AlertSection> sections =
        [
            new("🟢 Now", [state.Ms is null ? "Responding" : $"Response time {state.Ms} ms", outage]),
            new("📍 Where", [what, Where(sensor)]),
        ];
        const string line = "Responding again since {when}.";
        var card = new AlertCard("up", title, line, sections, Product.Lab, state.Since ?? now)
        {
            Summary = $"{line} {BoldTime(outage)}.",
            InSummary = [outage],
            Page = SensorsPage,
        };
        return new MailNote(title, "up", facts, card);
    }

    public static MailNote Warning(Sensor sensor, SensorState state)
    {
        const string line = "The sensor is still responding. This is a warning only.";
        var title = $"{sensor.Name}: {state.Note}";
        var what = SensorKinds.Describe(sensor);
        var card = new AlertCard("warn", title, line, [new("🟡 Details", [what, Where(sensor)])], Product.Lab)
        {
            Summary = AlertCard.Bold(line, "still responding"),
            Page = SensorsPage,
        };
        return new MailNote(title, "warn", [("Sensor", what), ("Group", GroupOf(sensor))], card);
    }

    public static MailNote Test(Sensor sensor, string by)
    {
        const string line = "Nothing is down. Alerts for this sensor will look like this.";
        var what = SensorKinds.Describe(sensor);
        List<(string, string)> facts =
        [
            ("Sensor", what),
            ("Group", GroupOf(sensor)),
            ("Test alert", $"Sent by {PersonName.Shown(by)} from the sensor page. Nothing is down."),
        ];
        List<AlertSection> sections = [new("📍 Sensor", [what, Where(sensor)])];
        var foot = $"{Product.Lab} · sent by {PersonName.Shown(by)}";
        var card = new AlertCard("test", $"Test alert for {sensor.Name}", line, sections, foot)
        {
            Summary = AlertCard.Bold(line, "Nothing is down"),
            Page = SensorsPage,
        };
        return new MailNote($"Test: {sensor.Name} is down", "down", facts, card);
    }

    // "Back up after 11 minutes down", the time is what matters
    private static string BoldTime(string outage) => outage.StartsWith(BackAfter, StringComparison.Ordinal)
        ? $"{BackAfter}**{outage[BackAfter.Length..]}**"
        : $"**{outage}**";

    public static string Span(TimeSpan time)
    {
        if (time.TotalSeconds < 90)
        {
            return $"{Math.Max(1, (int) time.TotalSeconds)} seconds";
        }
        if (time.TotalMinutes < 90)
        {
            return $"{Math.Round(time.TotalMinutes)} minutes";
        }
        return time.TotalHours < 36 ? $"{Math.Round(time.TotalHours)} hours" : $"{Math.Round(time.TotalDays)} days";
    }

    /// <summary>on this server's clock</summary>
    public static string Local(DateTime utc) =>
        TimeZoneInfo.Local.ToLocal(utc).ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);

    private List<string> NamesBehind(Sensor sensor) => NamesOf(waiting.Where(pair => pair.Value == sensor).Select(pair => pair.Key));

    private static List<string> NamesOf(IEnumerable<Sensor> sensors) => [.. sensors.Select(sensor => sensor.Name)];

    private static string GroupOf(Sensor sensor) => sensor.Group ?? "No group";

    private static string Where(Sensor sensor)
    {
        var every = sensor.Every switch
        {
            30 => "30 seconds",
            60 => "minute",
            300 => "5 minutes",
            3600 => "hour",
            _ => $"{sensor.Every} seconds",
        };
        return $"{GroupOf(sensor)} · checked every {every}";
    }

    private static string Few(List<string> names, int most = MostNames)
    {
        if (names.Count == 0)
        {
            return "None";
        }
        return names.Count > most
            ? $"{string.Join(", ", names.Take(most))} and {names.Count - most} more"
            : PlainText.Listed(names);
    }
}
