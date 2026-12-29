namespace RabbidLab.Server;

// files from before alert types, when every sensor had its own times or one of four presets
public sealed partial class Sensors
{
    /// <summary>at start. Marks the ones links use, and once gives every old sensor an alert type</summary>
    public void Settle(IEnumerable<string> usedByLinks)
    {
        var linked = usedByLinks.ToHashSet();
        lock (gate)
        {
            var saved = file.Read();
            foreach (var sensor in saved.Sensors)
            {
                sensor.Link = linked.Contains(sensor.Id);
            }

            if (!saved.Typed)
            {
                GiveTypes(saved);
                saved.Typed = true;
            }
            file.Save(saved);
        }
    }

    /// <summary>when new sensors used to alert, the first alert type starts from that</summary>
    public AlertRule StartAlerts()
    {
        lock (gate)
        {
            var saved = file.Read();
            return saved.Start ?? DefaultPreset(saved, Presets(saved));
        }
    }

    private void GiveTypes(SensorsFile saved)
    {
        var presets = Presets(saved);
        foreach (var sensor in saved.Sensors.Where(sensor => sensor.Expires is null && !IsRule(sensor.Rule)))
        {
            var isFollowing = sensor.Rule == "follow";
            var preset = presets.Find(rule => rule.Id == sensor.Rule);
            var times = OldTimes(sensor, preset) ?? DefaultPreset(saved, presets);
            var to = isFollowing ? alerts.Rule(DownKey(sensor)).To : sensor.Channels ?? [Channels.Email];
            var name = preset?.Name ?? TypeName(times);
            if (isFollowing)
            {
                name = sensor.Link ? "Watched links" : "Default";
            }

            sensor.Rule = times.After < 0 ? "none" : alerts.Match(times.After, times.Again, times.Back, to, name);
            sensor.Custom = null;
            sensor.Channels = null;
        }
    }

    private AlertRule? OldTimes(Sensor sensor, AlertRule? preset) => sensor.Rule switch
    {
        "follow" => alerts.Times(DownKey(sensor)),
        "custom" when sensor.Custom is not null => sensor.Custom,
        _ => preset,
    };

    private static List<AlertRule> Presets(SensorsFile saved)
    {
        if (saved.RulesOwned)
        {
            return saved.Rules;
        }

        List<AlertRule> presets =
        [
            new() { Id = "critical", Name = "Critical", After = 0, Again = 60 },
            new() { Id = "normal", Name = "Normal", After = 5 },
            new() { Id = "relaxed", Name = "Relaxed", After = 30 },
            new() { Id = "quiet", Name = "Quiet", After = -1, Back = false },
        ];
        foreach (var preset in presets)
        {
            if (saved.Rules.Find(rule => rule.Id == preset.Id) is { } changed)
            {
                preset.After = changed.After;
                preset.Again = changed.Again;
                preset.Back = changed.Back;
            }
        }
        return presets;
    }

    private static AlertRule DefaultPreset(SensorsFile saved, List<AlertRule> presets) =>
        presets.Find(rule => rule.Id == saved.Default) ?? presets.Find(rule => rule.Id == "normal") ?? presets[0];

    private static string TypeName(AlertRule times)
    {
        var after = times.After switch
        {
            0 => "Immediately",
            60 => "After 1 hour",
            _ => $"After {times.After} minutes",
        };
        var again = times.Again switch
        {
            60 => ", repeat hourly",
            360 => ", repeat every 6 hours",
            1440 => ", repeat daily",
            _ => "",
        };
        return after + again + (times.Back ? "" : ", no recovery alert");
    }
}
