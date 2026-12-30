namespace RabbidLab.Server;

public sealed partial class Sensors
{
    private readonly Dictionary<string, DateTime> gathering = [];
    private readonly HashSet<string> heldForQuiet = [];
    private readonly Dictionary<string, DateTime> tested = [];

    // Text is what goes in the history of its sensors
    private sealed record Outgoing(List<Sensor> Sensors, string Rule, MailNote Note, string Text, List<string> To);

    private sealed record Sent(Outgoing Alert, List<string> Went, List<string> Failed);

    private static string DownKey(Sensor sensor) => sensor.Link ? Alerts.LinkDown : Alerts.SensorDown;

    private static string WarnKey(Sensor sensor, SensorState state)
    {
        if (sensor.Kind == "cert" || state.Note?.StartsWith("Certificate", StringComparison.Ordinal) == true)
        {
            return "sensor.cert";
        }
        var isSpace = sensor.Kind == "disk" || state.Parts?.Exists(part => part.Key == "space" && part.State != "ok") == true;
        return isSpace ? "sensor.space" : "sensor.hardware";
    }

    private AlertRule TimesOf(Sensor sensor) => sensor.Rule == "none"
        ? new AlertRule { After = -1, Back = false }
        : Alerts.TimesOf(alerts.Type(sensor.Rule) ?? alerts.StartType());

    private List<string> ChannelsFor(Sensor sensor) =>
        sensor.Rule == "none" ? [] : (alerts.Type(sensor.Rule) ?? alerts.StartType()).To;

    // the ones that can send right now
    private List<string> SendsTo(Sensor sensor, string rule)
    {
        var isDown = rule is Alerts.SensorDown or Alerts.LinkDown;
        var to = isDown ? ChannelsFor(sensor) : alerts.Rule(rule).To;
        return [.. to.Where(channels.Ready)];
    }

    private async Task SendAlerts(CancellationToken stop)
    {
        List<Outgoing> outgoing;
        lock (gate)
        {
            outgoing = CollectAlerts();
        }

        // not under the lock, discord takes its time
        var sent = new List<Sent>();
        foreach (var alert in outgoing)
        {
            var (went, failed) = await alerts.Send(alert.Rule, alert.Note, alert.To, stop);
            sent.Add(new Sent(alert, went, failed));
        }

        lock (gate)
        {
            foreach (var sensor in sent.SelectMany(one => one.Alert.Sensors).Distinct())
            {
                LogSent(sensor, [.. sent.Where(one => one.Alert.Sensors.Contains(sensor))]);
            }
        }
    }

    private void LogSent(Sensor sensor, List<Sent> sent)
    {
        var state = StateOf(sensor);
        var went = sent.SelectMany(one => one.Went).ToList();
        if (went.Count > 0)
        {
            state.Log(Now, "email", $"{sent[0].Alert.Text} · {string.Join(", ", went)}");
        }
        foreach (var failed in sent.SelectMany(one => one.Failed))
        {
            state.Log(Now, "problem", $"Could not send to {failed}");
        }
        Changed();
    }

    private List<Outgoing> CollectAlerts()
    {
        var saved = file.Read();
        var active = saved.Sensors.Where(sensor => !sensor.Paused).ToList();
        var byId = saved.Sensors.ToDictionary(sensor => sensor.Id);
        var waiting = active
            .Select(sensor => (Sensor: sensor, Parent: DownParent(sensor, byId)))
            .Where(pair => pair.Parent is not null)
            .ToDictionary(pair => pair.Sensor, pair => pair.Parent!);
        var notes = new SensorNotes(active, waiting, StateOf, Now);

        var outgoing = new List<Outgoing>();
        foreach (var sensor in active.Where(sensor => !waiting.ContainsKey(sensor)))
        {
            if (AlertFor(sensor, StateOf(sensor), notes) is { } alert)
            {
                outgoing.Add(alert);
            }
        }
        outgoing.AddRange(GatheredAlerts(notes));
        return outgoing;
    }

    private Outgoing? AlertFor(Sensor sensor, SensorState state, SensorNotes notes)
    {
        if (state.Status == "down")
        {
            return DownAlert(sensor, state, notes);
        }

        // back with a warning is still back
        if (state.Alerted is not null && state.Status is "up" or "warn")
        {
            return BackAlert(sensor, state);
        }
        if (state.Status == "warn")
        {
            return WarningAlert(sensor, state);
        }

        state.Warned = null;
        heldForQuiet.RemoveWhere(held => held.StartsWith($"{sensor.Id}:", StringComparison.Ordinal));
        return null;
    }

    private Outgoing? DownAlert(Sensor sensor, SensorState state, SensorNotes notes)
    {
        var rule = DownKey(sensor);
        var times = TimesOf(sensor);
        var to = SendsTo(sensor, rule);
        if (times.After < 0 || to.Count == 0)
        {
            return null;
        }

        // an alert from the outage before doesn't count for this one
        var last = state.Alerted >= state.Since ? state.Alerted : null;
        var isFirst = last is null;
        var isDue = isFirst
            ? IsPast(state.Since ?? Now, times.After)
            : times.Again > 0 && IsPast(last!.Value, times.Again);
        if (!isDue || IsHeld(sensor, rule, isFirst ? $"{sensor.Name} is down" : $"{sensor.Name} is still down", to))
        {
            return null;
        }
        if (isFirst && file.Read().Gather)
        {
            gathering.TryAdd(sensor.Id, Now);
            return null;
        }

        state.Alerted = Now;
        Changed();
        var text = isFirst ? "Alert sent: down" : "Alert resent: still down";
        return new Outgoing([sensor], rule, notes.Down(sensor, isRepeat: !isFirst), text, to);
    }

    private Outgoing? BackAlert(Sensor sensor, SensorState state)
    {
        var rule = DownKey(sensor);
        var to = SendsTo(sensor, rule);
        var isWanted = TimesOf(sensor).Back && to.Count > 0;
        if (isWanted && IsHeld(sensor, rule, $"{sensor.Name} is back up", to))
        {
            return null;
        }

        state.Alerted = null;
        Changed();
        return isWanted
            ? new Outgoing([sensor], rule, SensorNotes.BackUp(sensor, state, Now), "Alert sent: back up", to)
            : null;
    }

    private Outgoing? WarningAlert(Sensor sensor, SensorState state)
    {
        var key = WarnKey(sensor, state);
        var rule = alerts.Rule(key);
        var to = SendsTo(sensor, key);
        var isRepeat = state.Warned is not null;
        var isDue = state.Warned is not { } last || rule.Again > 0 && IsPast(last, rule.Again);
        if (!rule.On || !isDue || to.Count == 0 || IsHeld(sensor, key, $"{sensor.Name}: {state.Note}", to))
        {
            return null;
        }

        state.Warned = Now;
        Changed();
        var text = isRepeat ? "Alert resent: warning" : "Alert sent: warning";
        return new Outgoing([sensor], key, SensorNotes.Warning(sensor, state), text, to);
    }

    private bool IsPast(DateTime from, int minutes) => (Now - from).TotalMinutes >= minutes;

    // nothing is marked as sent, so it still goes out after quiet hours
    private bool IsHeld(Sensor sensor, string rule, string title, List<string> to)
    {
        var key = $"{sensor.Id}:{rule}";
        if (!alerts.Holds(rule, Now))
        {
            heldForQuiet.Remove(key);
            return false;
        }

        // in the history once, not every 5 seconds
        if (heldForQuiet.Add(key))
        {
            alerts.Held(rule, title, to);
        }
        return true;
    }

    // everything that went down since the first one, in one alert
    private List<Outgoing> GatheredAlerts(SensorNotes notes)
    {
        var saved = file.Read();
        if (gathering.Count == 0 || saved.Gather && (Now - gathering.Values.Min()).TotalSeconds < saved.GatherSecs)
        {
            return [];
        }

        var ready = notes.AllDown
            .Where(sensor => gathering.ContainsKey(sensor.Id))
            .Select(sensor => (Sensor: sensor, To: SendsTo(sensor, DownKey(sensor))))
            .Where(pair => pair.To.Count > 0)
            .ToList();
        gathering.Clear();
        foreach (var (sensor, _) in ready)
        {
            StateOf(sensor).Alerted = Now;
        }
        Changed();

        var text = ready.Count == 1
            ? "Alert sent: down"
            : $"Alert sent: down, grouped with {PlainText.Count(ready.Count - 1, "other sensor", "other sensors")}";
        var outgoing = new List<Outgoing>();
        foreach (var channel in ready.SelectMany(pair => pair.To).Distinct())
        {
            var together = ready.Where(pair => pair.To.Contains(channel)).Select(pair => pair.Sensor).ToList();
            outgoing.Add(new Outgoing(together, DownKey(together[0]), notes.DownTogether(together), text, [channel]));
        }
        return outgoing;
    }

    /// <summary>sends the down alert as a test, once every 10 seconds at most</summary>
    public async Task<(List<string> Went, List<string> Failed, string? Problem)> TestAlert(string id, string by, CancellationToken stop)
    {
        Sensor? sensor;
        List<string> to;
        lock (gate)
        {
            sensor = Find(id);
            to = sensor is null ? [] : SendsTo(sensor, DownKey(sensor));
            if (WhyNoTest(sensor, to) is { } problem)
            {
                return ([], [], problem);
            }
            tested[id] = Now;
        }

        var went = new List<string>();
        var failed = new List<string>();
        var note = SensorNotes.Test(sensor!, by);
        foreach (var channel in to)
        {
            var problem = await channels.Send(channel, note, stop);
            var name = channels.Name(channel);
            if (problem is null)
            {
                went.Add(name);
            }
            else
            {
                failed.Add($"Could not send to {name}: {problem}");
            }
        }

        lock (gate)
        {
            LogTest(StateOf(id), went, failed);
        }
        return (went, failed, null);
    }

    private string? WhyNoTest(Sensor? sensor, List<string> to)
    {
        if (sensor is null)
        {
            return Gone;
        }
        if (sensor.Rule == "none")
        {
            return "This sensor is set to never alert. Select an alert type first.";
        }
        if (to.Count == 0)
        {
            return "Its alert type has no notifications. Add notifications to it in Settings > Alert rules.";
        }
        return tested.TryGetValue(sensor.Id, out var last) && (Now - last).TotalSeconds < 10
            ? "A test alert was just sent. Try again in a few seconds."
            : null;
    }

    private void LogTest(SensorState state, List<string> went, List<string> failed)
    {
        if (went.Count > 0)
        {
            state.Log(Now, "email", $"Sent a test alert · {string.Join(", ", went)}");
        }
        foreach (var problem in failed)
        {
            state.Log(Now, "problem", problem);
        }
        Changed();
    }

    /// <summary>for Settings, what sends to this notification</summary>
    public (int Sensors, int Links, List<string> Names) Using(string channel)
    {
        lock (gate)
        {
            var users = file.Read().Sensors.Where(sensor => ChannelsFor(sensor).Contains(channel)).ToList();
            var names = users.Select(sensor => sensor.Name).Order(StringComparer.CurrentCultureIgnoreCase);
            var links = users.Count(sensor => sensor.Link);
            return (users.Count - links, links, [.. names]);
        }
    }

    /// <summary>how many sensors use each alert type and each warning rule</summary>
    public object RuleCounts()
    {
        lock (gate)
        {
            var all = file.Read().Sensors.Where(sensor => sensor.Expires is null).ToList();
            return new Dictionary<string, object>
            {
                ["types"] = alerts.Types().ToDictionary(type => type.Id, type => CountRule(all, type.Id)),
                ["none"] = CountRule(all, "none"),
                ["sensor.cert"] = new { count = all.Count(sensor => sensor.Kind == "cert" || sensor.CertDays is not null) },
                ["sensor.space"] = new { count = all.Count(sensor => sensor.Kind == "disk" || Watches(sensor, "space")) },
                ["sensor.hardware"] = new { count = all.Count(WatchesHardware) },
            };
        }
    }

    private static object CountRule(List<Sensor> all, string rule) => new
    {
        sensors = all.Count(sensor => sensor.Rule == rule && !sensor.Link),
        links = all.Count(sensor => sensor.Rule == rule && sensor.Link),
    };

    private static bool Watches(Sensor sensor, params string[] parts) =>
        (sensor.Watch ?? [.. SensorKinds.Parts(sensor.Kind)]).Exists(parts.Contains);

    private static bool WatchesHardware(Sensor sensor) => sensor.Kind switch
    {
        "hw" => true,
        "nas" => Watches(sensor, "pools", "disks", "memory"),
        "vmware" => Watches(sensor, "hosts", "alarms", "memory"),
        "unifi" => true,
        "snmp" => Watches(sensor, "battery", "power"),
        _ => false,
    };

    public object Gathering()
    {
        lock (gate)
        {
            var saved = file.Read();
            return new { on = saved.Gather, secs = saved.GatherSecs };
        }
    }

    /// <summary>for a deleted alert type, says how many moved</summary>
    public int Retype(string from, string to)
    {
        lock (gate)
        {
            var saved = file.Read();
            var moving = saved.Sensors.Where(sensor => sensor.Rule == from).ToList();
            foreach (var sensor in moving)
            {
                sensor.Rule = to;
            }
            file.Save(saved);
            return moving.Count;
        }
    }
}
